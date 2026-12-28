using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

// Finds GGUF models on huggingface.co, without an account. Everything in an answer is checked before it is used. No window code.

sealed class HubModel
{
    public string Repo;
    public long Downloads;
    public long Likes;
    public bool Gated;
}

sealed class HubFile
{
    public string Repo;
    public string Path; // in the repository, with "/"
    public string Revision; // the commit, so that the file cannot change under the download
    public long Size;
    public string Sha256;
    public string Quant; // "Q4_K_M"; "" = the name does not say
}

// the files that can be loaded; Skipped counts the GGUF files that cannot
sealed class HubFiles : List<HubFile>
{
    public int Skipped;
    public List<(string Path, string Reason)> SkippedFiles = new List<(string, string)>(); // "split", "projector", "unusable"

    public void Skip(string path, string reason)
    {
        Skipped++;
        SkippedFiles.Add((TextClean.Clean(path, MaxShown), reason));
    }

    const int MaxShown = 300;
}

static class ModelHub
{
    const string Home = "https://huggingface.co";
    static readonly string[] ApiHosts = { "huggingface.co" };
    const int MaxAnswerBytes = 2 << 20,
        MaxModels = 30,
        MaxFiles = 500,
        MaxPages = 5,
        MaxWords = 200,
        MaxLink = 2000,
        MaxPath = 300,
        MaxParts = 5,
        AnswerSeconds = 20;

    // one part of a repository name
    const string NamePart = @"[A-Za-z0-9_][A-Za-z0-9._-]{0,95}";

    public static bool IsRepo(string repo)
    {
        return repo != null
            && !repo.Contains("..", StringComparison.Ordinal)
            && Regex.IsMatch(repo, @"\A" + NamePart + "/" + NamePart + @"\z");
    }

    // A path inside a repository that is also safe as part of an address and a file name.
    public static bool IsFilePath(string path)
    {
        if (string.IsNullOrEmpty(path) || path.Length > MaxPath || !path.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase))
            return false;
        for (int i = 0; i < path.Length; i++)
        {
            char c = path[i];
            if (c < 0x20 || (c >= 0x7f && c <= 0x9f) || "\\:?*\"<>|".IndexOf(c) >= 0)
                return false;
            if (TextClean.IsInvisible(c) || TextClean.IsTag(path, i))
                return false;
        }
        var parts = path.Split('/');
        return parts.Length <= MaxParts && parts.All(p => p.Length > 0 && p != "." && p != "..");
    }

    static bool IsRevision(string sha)
    {
        return sha != null && sha.Length == 40 && ModelDownload.IsHex(sha);
    }

    public static string DownloadUrl(HubFile file)
    {
        if (file == null || !IsRepo(file.Repo) || !IsRevision(file.Revision) || !IsFilePath(file.Path))
            throw new ArgumentException("file");
        string path = string.Join("/", file.Path.Split('/').Select(Uri.EscapeDataString));
        return Home + "/" + file.Repo + "/resolve/" + file.Revision + "/" + path;
    }

    // A pasted address of a model or of one of its files. File is null for the model itself. Anything else is null.
    public static (string Repo, string File)? ParseLink(string text)
    {
        text = text?.Trim();
        if (text == null || text.Length > MaxLink || !text.StartsWith(Home + "/", StringComparison.OrdinalIgnoreCase))
            return null;
        string rest = text.Substring(Home.Length + 1);
        int end = rest.IndexOfAny(new[] { '?', '#' });
        if (end >= 0)
            rest = rest.Substring(0, end);
        var parts = rest.TrimEnd('/').Split('/');
        if (parts.Length < 2)
            return null;
        string repo = parts[0] + "/" + parts[1];
        // these first words are pages of the site, not owners
        if (!IsRepo(repo) || parts[0] == "datasets" || parts[0] == "spaces" || parts[0] == "api")
            return null;
        if (parts.Length == 2 || parts.Length >= 4 && parts[2] == "tree")
            return (repo, null);
        if (parts.Length < 5 || parts[2] != "blob" && parts[2] != "resolve")
            return null;
        var names = parts.Skip(4).Select(Uri.UnescapeDataString).ToArray();
        if (names.Any(n => n.Contains('/')))
            return null;
        string file = string.Join("/", names);
        return IsFilePath(file) ? (repo, file) : null;
    }

    public static async Task<List<HubModel>> Search(string words, CancellationToken stop, Func<HttpMessageHandler> handler = null)
    {
        words = TextClean.Clean(words, MaxWords).Trim();
        if (words.Length == 0)
            return new List<HubModel>();
        string linked = ParseLink(words)?.Repo;
        words = linked ?? words;
        string url =
            Home
            + "/api/models?search="
            + Uri.EscapeDataString(words)
            + "&filter=gguf&sort=downloads&direction=-1&limit="
            + MaxModels
            + "&expand%5B%5D=downloads&expand%5B%5D=likes&expand%5B%5D=gated";
        using var client = ModelDownload.Client(handler);
        var (json, _) = await Ask(client, new Uri(url), stop).ConfigureAwait(false);
        var found = ParseSearch(json);
        if (linked == null)
            return found;
        // a pasted address means this one model, also when the search does not list it
        return new List<HubModel>
        {
            found.Find(m => m.Repo.Equals(linked, StringComparison.OrdinalIgnoreCase)) ?? new HubModel { Repo = linked },
        };
    }

    public static async Task<List<HubFile>> Files(string repo, CancellationToken stop, Func<HttpMessageHandler> handler = null)
    {
        if (!IsRepo(repo))
            throw new ModelDownloadException("gone", "This is not the name of a model.");
        using var client = ModelDownload.Client(handler);
        var (info, _) = await Ask(client, new Uri(Home + "/api/models/" + repo + "?expand%5B%5D=sha"), stop).ConfigureAwait(false);
        string revision = ParseRevision(info);
        var files = new HubFiles();
        var next = new Uri(Home + "/api/models/" + repo + "/tree/" + revision + "?recursive=true");
        for (int page = 0; next != null && page < MaxPages; page++)
        {
            var (json, link) = await Ask(client, next, stop).ConfigureAwait(false);
            ParseTree(json, repo, revision, files);
            next = NextPage(link);
        }
        return files;
    }

    static async Task<(string json, string link)> Ask(HttpClient client, Uri address, CancellationToken stop)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(TimeSpan.FromSeconds(AnswerSeconds));
        try
        {
            using var answer = await ModelDownload.Send(client, address, ApiHosts, 0, limit.Token).ConfigureAwait(false);
            int status = (int)answer.StatusCode;
            // without an account the site says 401 for a model that is not there
            if (status == 401 || status == 403 || status == 404 || status == 410)
                throw new ModelDownloadException("gone", "This model was not found, or it is private.");
            if (status == 429)
                throw new ModelDownloadException("limit", "The site asks to wait before more searches.");
            if (status != 200)
                throw new ModelDownloadException("net", "The site did not answer.");
            using var body = await answer.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
            var bytes = new MemoryStream();
            var buffer = new byte[16 * 1024];
            int count;
            while ((count = await body.ReadAsync(buffer, 0, buffer.Length, limit.Token).ConfigureAwait(false)) > 0)
            {
                if (bytes.Length + count > MaxAnswerBytes)
                    throw new ModelDownloadException("limit", "The answer of the site is too large.");
                bytes.Write(buffer, 0, count);
            }
            string link = answer.Headers.TryGetValues("Link", out var values) ? string.Join(",", values) : null;
            return (Encoding.UTF8.GetString(bytes.GetBuffer(), 0, (int)bytes.Length), link);
        }
        catch (Exception e)
            when (!stop.IsCancellationRequested && (e is HttpRequestException || e is IOException || e is OperationCanceledException))
        {
            throw new ModelDownloadException("net", "The site could not be reached.", e);
        }
    }

    // the address of the next page from a Link header, only on the same site
    public static Uri NextPage(string link)
    {
        var found = Regex.Match(link ?? "", "<([^<>]{1,4000})>\\s*;\\s*rel=\"next\"");
        return
            found.Success && Uri.TryCreate(found.Groups[1].Value, UriKind.Absolute, out var next) && ModelDownload.IsAllowed(next, ApiHosts)
            ? next
            : null;
    }

    static JsonDocument Parse(string json, JsonValueKind kind)
    {
        JsonDocument document = null;
        try
        {
            document = JsonDocument.Parse(json ?? "");
        }
        catch (JsonException) { } // refused below
        if (document?.RootElement.ValueKind == kind)
            return document;
        document?.Dispose();
        throw new ModelDownloadException("net", "The answer of the site could not be read.");
    }

    public static List<HubModel> ParseSearch(string json)
    {
        var models = new List<HubModel>();
        using var document = Parse(json, JsonValueKind.Array);
        foreach (var item in document.RootElement.EnumerateArray())
        {
            if (models.Count >= MaxModels)
                break;
            string repo = Text(item, "id");
            if (!IsRepo(repo))
                continue;
            // "gated" is false, "auto" or "manual"; anything unknown counts as gated
            bool open = !item.TryGetProperty("gated", out var gated) || gated.ValueKind == JsonValueKind.False;
            models.Add(
                new HubModel
                {
                    Repo = repo,
                    Downloads = Number(item, "downloads"),
                    Likes = Number(item, "likes"),
                    Gated = !open,
                }
            );
        }
        return models;
    }

    public static string ParseRevision(string json)
    {
        using var document = Parse(json, JsonValueKind.Object);
        string sha = Text(document.RootElement, "sha");
        if (!IsRevision(sha))
            throw new ModelDownloadException("net", "The answer of the site could not be read.");
        return sha;
    }

    // Adds the files of one page of a repository's list.
    public static void ParseTree(string json, string repo, string revision, HubFiles into)
    {
        using var document = Parse(json, JsonValueKind.Array);
        foreach (var item in document.RootElement.EnumerateArray())
        {
            string path = Text(item, "path");
            if (Text(item, "type") != "file" || !path.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase))
                continue;
            if (into.Count + into.Skipped >= MaxFiles)
                break;
            bool hasLfs = item.TryGetProperty("lfs", out var lfs) && lfs.ValueKind == JsonValueKind.Object;
            string sha = hasLfs ? Text(lfs, "oid") : "";
            long size = hasLfs ? Number(lfs, "size") : 0;
            if (path.Contains("mmproj", StringComparison.OrdinalIgnoreCase) || IsHelper(repo, path, size))
                into.Skip(path, "projector");
            else if (Regex.IsMatch(path, @"-\d{5}-of-\d{5}\.gguf\z", RegexOptions.IgnoreCase))
                into.Skip(path, "split");
            else if (!IsFilePath(path) || !ModelDownload.IsSha256(sha) || size <= 0 || size > ModelDownload.MaxBytes)
                into.Skip(path, "unusable");
            else
                into.Add(
                    new HubFile
                    {
                        Repo = repo,
                        Path = path,
                        Revision = revision,
                        Size = size,
                        Sha256 = sha.ToLowerInvariant(),
                        Quant = Quant(path),
                    }
                );
        }
    }

    // Small parts that lie beside a model and only help it (guess ahead, or steer how it is packed). Alone they are no model,
    // and their small size would make a model look as if it fits.
    // "MTP" at the end of a name is no sign: such files are whole models with the part for guessing inside.
    static bool IsHelper(string repo, string path, long size)
    {
        if (
            Regex.IsMatch(
                path,
                @"(\A|/)(mtp|dflash|draft|eagle3?)[-_./]|(?<![A-Za-z0-9])(lora|imatrix)(?![A-Za-z0-9])",
                RegexOptions.IgnoreCase
            )
        )
            return true;
        double billions = Billions(path.Substring(path.LastIndexOf('/') + 1));
        if (billions == 0)
            billions = Billions(repo);
        return size > 0 && size < billions * LeastBytesPerValue * 1e9;
    }

    const double LeastBytesPerValue = 0.12; // the strongest packing still takes about 0.25

    // "Qwen4-35B-A3B" = 35: how many values the name says the model has, in billions. 0 = it does not say
    static double Billions(string name)
    {
        double most = 0;
        foreach (Match m in Regex.Matches(name, @"(?<![A-Za-z0-9.])[EA]?(\d{1,4}(?:\.\d{1,2})?)B(?![A-Za-z0-9])", RegexOptions.IgnoreCase))
            most = Math.Max(most, double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
        return most;
    }

    // The file that stands for the whole model in a list: the one to offer, else the smallest. null = none can be used
    public static HubFile Typical(List<HubFile> files, long totalMemory)
    {
        return Suggest(files, totalMemory) ?? files?.OrderBy(f => f.Size).FirstOrDefault();
    }

    public static string Quant(string path)
    {
        string name = path.Substring(path.LastIndexOf('/') + 1);
        var found = Regex.Matches(
            name,
            @"(?<![A-Za-z0-9])([IT]?Q[1-8](_[A-Z0-9]{1,3}){0,3}|BF16|F16|F32)(?![A-Za-z0-9])",
            RegexOptions.IgnoreCase
        );
        return found.Count == 0 ? "" : found[found.Count - 1].Value.ToUpperInvariant();
    }

    // lower is better; from BelowQ4 on the answers get clearly worse
    const int BelowQ4 = 100;
    static readonly string[] Preferred = { "Q4_K_M", "Q4_K_XL", "Q4_K_L", "Q4_K_S", "Q5_K_M", "Q5_K_S", "IQ4_XS", "IQ4_NL" };

    static int Rank(string quant)
    {
        int at = Array.IndexOf(Preferred, quant);
        if (at >= 0)
            return at;
        var number = Regex.Match(quant ?? "", @"\A[IT]?Q([1-8])");
        if (!number.Success)
            return string.IsNullOrEmpty(quant) ? 60 : 50; // 16 and 32 bit: large for what they add
        int bits = number.Groups[1].Value[0] - '0';
        return bits >= 4 ? 10 + bits : BelowQ4 + 4 - bits;
    }

    // so strongly compressed that the answers get clearly worse
    public static bool IsWeak(string quant)
    {
        return Rank(quant) >= BelowQ4;
    }

    // The file to offer first: one that fits, not below Q4 while a Q4 fits, roomy before tight. null = none is known to fit.
    public static HubFile Suggest(List<HubFile> files, long totalMemory)
    {
        var fitting = (files ?? new List<HubFile>())
            .Select(f => (File: f, Level: ModelFit.Judge(f.Size, null, totalMemory).Level, Rank: Rank(f.Quant)))
            .Where(x => x.Level == "good" || x.Level == "tight")
            .ToList();
        return fitting
            .OrderBy(x => x.Rank >= BelowQ4)
            .ThenBy(x => x.Level != "good")
            .ThenBy(x => x.Rank)
            .ThenByDescending(x => x.File.Size)
            .Select(x => x.File)
            .FirstOrDefault();
    }

    static string Text(JsonElement item, string name)
    {
        return item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : "";
    }

    static long Number(JsonElement item, string name)
    {
        return
            item.ValueKind == JsonValueKind.Object
            && item.TryGetProperty(name, out var v)
            && v.ValueKind == JsonValueKind.Number
            && v.TryGetInt64(out long n)
            && n > 0
            ? n
            : 0;
    }
}
