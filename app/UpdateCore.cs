using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

// The list of published versions and the download of one of them, from the releases of one fixed GitHub repository.
// Nothing in the answer chooses where a file is loaded from: the address is made from the version number. The setup
// file (Mac: the zip of the app) must match the checksum of its release.
static class UpdateCore
{
    public const string Repo = "AbishekMahi/chilli-terminal";
    public const string Page = "https://github.com/" + Repo + "/releases";
    public const string ListUrl = "https://api.github.com/repos/" + Repo + "/releases?per_page=30";
    const string Sums = "SHA256SUMS.txt";
    const string FileBase = "https://github.com/" + Repo + "/releases/download/v";
    const int MaxList = 4 << 20,
        MaxSums = 64 << 10,
        MaxNotes = 6000,
        ListSeconds = 20,
        CopyBuffer = 81920;
    const long MaxSetup = 400L << 20;
    const string DownloadTable = @"(?ms)^<!-- downloads -->$.*?^<!-- /downloads -->$\n*";

    public sealed class Release
    {
        public string version { get; set; }
        public string date { get; set; }
        public string notes { get; set; }
        public bool setup { get; set; }
        public long downloads { get; set; }
    }

    // "1.6.0" only: any other name is never used in an address or a file name.
    public static bool IsVersion(string v)
    {
        return v != null && Regex.IsMatch(v, @"\A(0|[1-9]\d{0,4})\.(0|[1-9]\d{0,4})\.(0|[1-9]\d{0,4})\z");
    }

    public static bool Newer(string a, string b)
    {
        return IsVersion(a) && IsVersion(b) && Version.Parse(a) > Version.Parse(b);
    }

    public static string SetupName(string v)
    {
        return "Chilli-" + v + "-Setup.exe";
    }

    public static string MacName(string v)
    {
        return "Chilli-" + v + "-mac-arm64.zip";
    }

    // the file of a release that this system installs
    public static string FileName(string v)
    {
        return Os.Mac ? MacName(v) : SetupName(v);
    }

    public static string FileUrl(string v, string file)
    {
        if (!IsVersion(v))
            throw new ArgumentException("version");
        return FileBase + v + "/" + file;
    }

    // Newest first, without drafts, test versions and odd names.
    public static List<Release> Parse(string json)
    {
        var res = new List<Release>();
        using (var d = JsonDocument.Parse(json))
        {
            if (d.RootElement.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("The answer is not a list of versions.");
            foreach (var r in d.RootElement.EnumerateArray())
            {
                if (r.ValueKind != JsonValueKind.Object || True(r, "draft") || True(r, "prerelease"))
                    continue;
                string tag = Text(r, "tag_name"),
                    v = tag.StartsWith("v", StringComparison.Ordinal) ? tag.Substring(1) : "";
                if (!IsVersion(v) || res.Any(x => x.version == v))
                    continue;
                var files = new HashSet<string>();
                long loads = 0;
                if (r.TryGetProperty("assets", out var al) && al.ValueKind == JsonValueKind.Array)
                    foreach (var a in al.EnumerateArray())
                        if (a.ValueKind == JsonValueKind.Object)
                        {
                            // every update also loads the checksum file, so it does not count
                            string n = Text(a, "name");
                            files.Add(n);
                            if (
                                n != Sums
                                && a.TryGetProperty("download_count", out var dc)
                                && dc.ValueKind == JsonValueKind.Number
                                && dc.TryGetInt64(out long k)
                                && k > 0
                            )
                                loads += k;
                        }
                // the table of downloads at the top of a release page is for the browser, not for Settings > Updates
                string notes = Regex.Replace(Text(r, "body").Replace("\r", ""), DownloadTable, ""),
                    date = Text(r, "published_at");
                res.Add(
                    new Release
                    {
                        version = v,
                        date = Regex.IsMatch(date, @"\A\d{4}-\d\d-\d\dT") ? date.Substring(0, 10) : "",
                        downloads = loads,
                        notes = notes.Length > MaxNotes ? notes.Substring(0, MaxNotes) + "\n…" : notes,
                        setup = files.Contains(FileName(v)) && files.Contains(Sums),
                    }
                );
            }
        }
        return res.OrderByDescending(x => Version.Parse(x.version)).ToList();
    }

    static string Text(JsonElement r, string k)
    {
        return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
    }

    static bool True(JsonElement r, string k)
    {
        return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
    }

    // The checksum of one file from the list ("<64 hex>  <name>"), or null.
    public static string SumFor(string sums, string file)
    {
        foreach (var l in (sums ?? "").Split('\n'))
        {
            var m = Regex.Match(l.TrimEnd('\r'), @"\A([0-9a-fA-F]{64}) [ *](\S+)\z");
            if (m.Success && m.Groups[2].Value == file)
                return m.Groups[1].Value.ToLowerInvariant();
        }
        return null;
    }

    static HttpClient Client()
    {
        HttpMessageHandler send = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 5,
            UseCookies = false,
        };
#if MAC && TESTDRIVE
        send = MacTestFeed.Handler() ?? send; // test builds only: releases from a folder
#endif
        var h = new HttpClient(send) { Timeout = Timeout.InfiniteTimeSpan };
        // GitHub refuses requests without a name
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Chilli-Terminal");
        return h;
    }

    static async Task<string> GetText(HttpClient h, string url, int max, CancellationToken ct)
    {
        using (var r = await h.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
        {
            r.EnsureSuccessStatusCode();
            using (var s = await r.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            using (var m = new MemoryStream())
            {
                await Copy(s, m, max, null, ct).ConfigureAwait(false);
                return Encoding.UTF8.GetString(m.ToArray());
            }
        }
    }

    // Stops at max bytes, whatever the server promised.
    public static async Task Copy(Stream from, Stream to, long max, Action<long> done, CancellationToken ct)
    {
        var b = new byte[CopyBuffer];
        long n = 0;
        int k;
        while ((k = await from.ReadAsync(b, 0, b.Length, ct).ConfigureAwait(false)) > 0)
        {
            n += k;
            if (n > max)
                throw new InvalidDataException("The file is larger than expected.");
            await to.WriteAsync(b, 0, k, ct).ConfigureAwait(false);
            done?.Invoke(n);
        }
    }

    public static async Task<List<Release>> List()
    {
        using (var c = new CancellationTokenSource(TimeSpan.FromSeconds(ListSeconds)))
        using (var h = Client())
            return Parse(await GetText(h, ListUrl, MaxList, c.Token).ConfigureAwait(false));
    }

    // room that stays free on the disk beyond the download itself (unpacking and installing need it)
    const long SpareBytes = 600L << 20;
    public const string Part = ".part";

    internal static Func<string, long> FreeSpace = dir => new DriveInfo(dir).AvailableFreeSpace; // tests replace it

    // The checked setup file, still open: Windows lets nobody change it until the caller closes it. A file that is already
    // there (downloaded ahead of time) is used only when it matches the checksum GitHub gives now. A download that was cut
    // off goes on where it stopped. dir keeps the file of one version only. client: tests replace it.
    public static async Task<FileStream> Download(
        string version,
        string dir,
        Action<int> percent,
        CancellationToken ct,
        Func<HttpClient> client = null
    )
    {
        string name = FileName(version),
            url = FileUrl(version, name),
            file = Path.Combine(dir, name),
            part = file + Part;
        using (var h = (client ?? Client)())
        {
            string want = SumFor(await GetText(h, FileUrl(version, Sums), MaxSums, ct).ConfigureAwait(false), name);
            if (want == null)
                throw new InvalidDataException("This version has no checksum for its download.");
            PrivateFolder(dir);
            Keep(dir, name);
            if (File.Exists(file))
                try
                {
                    return OpenChecked(file, want);
                }
                catch (InvalidDataException) { } // changed, or the release was: load it again
            long had = File.Exists(part) ? new FileInfo(part).Length : 0;
            if (had > 0 && Matches(part, want)) // Chilli was ended after the last byte
            {
                File.Move(part, file, true);
                return OpenChecked(file, want);
            }
            using (var ask = new HttpRequestMessage(HttpMethod.Get, url))
            {
                if (had > 0 && had < MaxSetup)
                    ask.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(had, null);
                using (var r = await h.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                {
                    bool more = r.StatusCode == System.Net.HttpStatusCode.PartialContent && r.Content.Headers.ContentRange?.From == had;
                    if (!more && had > 0 && !r.IsSuccessStatusCode)
                        File.Delete(part); // the server cannot go on from there: the next try starts again
                    r.EnsureSuccessStatusCode();
                    if (!more)
                        had = 0;
                    long rest = r.Content.Headers.ContentLength ?? 0,
                        size = rest > 0 ? had + rest : 0;
                    if (size > MaxSetup)
                        throw new InvalidDataException("The file is larger than expected.");
                    if (FreeSpace(dir) < rest + SpareBytes)
                        throw new IOException("There is not enough free space on the disk for the update.");
                    int last = -1;
                    using (var s = await r.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
                    using (var f = new FileStream(part, more ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None))
                        await Copy(
                                s,
                                f,
                                MaxSetup - had,
                                n =>
                                {
                                    int p = size > 0 ? (int)Math.Min(100, (had + n) * 100 / size) : 0;
                                    if (p != last)
                                        percent?.Invoke(last = p);
                                },
                                ct
                            )
                            .ConfigureAwait(false);
                }
            }
            OpenChecked(part, want).Dispose();
            File.Move(part, file, true);
            return OpenChecked(file, want);
        }
    }

    // a folder of this user for the downloads, never a link to somewhere else
    static void PrivateFolder(string dir)
    {
        if (new DirectoryInfo(dir).LinkTarget != null)
            throw new IOException("The update folder is a link, so it was not used.");
        Os.PrivateDir(dir);
    }

    // Removes every download but the one of this name (and its unfinished part); null = all of them.
    public static void Keep(string dir, string name)
    {
        try
        {
            if (!Directory.Exists(dir) || new DirectoryInfo(dir).LinkTarget != null)
                return;
            foreach (string f in Directory.GetFiles(dir))
            {
                string n = Path.GetFileName(f);
                if (n.StartsWith("Chilli-", StringComparison.Ordinal) && n != name && n != name + Part)
                    File.Delete(f);
            }
        }
        catch (IOException) { } // in use: it goes next time
        catch (UnauthorizedAccessException) { }
    }

    static bool Matches(string file, string sha256)
    {
        using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            return CryptographicOperations.FixedTimeEquals(SHA256.HashData(f), Convert.FromHexString(sha256));
    }

    public static FileStream OpenChecked(string file, string sha256)
    {
        var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(f), Convert.FromHexString(sha256)))
                throw new InvalidDataException("The downloaded file does not match its checksum, so it was not used.");
            f.Position = 0;
            return f;
        }
        catch
        {
            f.Dispose();
            try
            {
                File.Delete(file);
            }
            catch { }
            throw;
        }
    }
}
