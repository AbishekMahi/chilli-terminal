using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

// Loads one large file of a known size and checksum: resumable, only from the hosts the caller allows. No window code.

sealed class ModelDownloadException : Exception
{
    // "space", "net", "gated", "gone", "changed", "limit" or "path": the page has a sentence for each
    public string Code { get; }

    public ModelDownloadException(string code, string message, Exception inner = null)
        : base(message, inner)
    {
        Code = code;
    }
}

static class ModelDownload
{
    public static readonly string[] HuggingFaceHosts = { "huggingface.co", "*.huggingface.co", "*.hf.co" };
    public const string Part = ".part";
    public const long MaxBytes = 200L << 30;
    const long SpareBytes = 2L << 30;
    const int MaxRedirects = 5,
        MaxFailures = 5,
        MaxAttempts = 40,
        BufferBytes = 128 * 1024,
        ReportMs = 200;

    internal static Func<string, long> FreeSpace = dir => new DriveInfo(dir).AvailableFreeSpace; // tests replace it
    internal static TimeSpan Stall = TimeSpan.FromSeconds(30); // the longest wait without a byte; tests shorten it
    internal static TimeSpan RetryWait = TimeSpan.FromSeconds(2);

    // The connection could not be kept up, so the next try goes on from what is on the disk.
    sealed class Again : Exception
    {
        public Again(Exception inner = null)
            : base("The connection was lost.", inner) { }
    }

    public static HttpClient Client(Func<HttpMessageHandler> handler)
    {
        var send =
            handler?.Invoke()
            ?? new SocketsHttpHandler
            {
                // redirects are followed by hand, so that each address is checked
                AllowAutoRedirect = false,
                UseCookies = false,
                ConnectTimeout = TimeSpan.FromSeconds(20),
            };
        var client = new HttpClient(send) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Chilli-Terminal");
        return client;
    }

    public static bool IsAllowed(Uri address, string[] hosts)
    {
        if (address == null || !address.IsAbsoluteUri || address.Scheme != Uri.UriSchemeHttps)
            return false;
        if (!address.IsDefaultPort || address.UserInfo.Length > 0)
            return false;
        string host = address.IdnHost;
        foreach (string allowed in hosts)
        {
            bool match = allowed.StartsWith("*.", StringComparison.Ordinal)
                ? host.Length > allowed.Length - 1 && host.EndsWith(allowed.Substring(1), StringComparison.OrdinalIgnoreCase)
                : host.Equals(allowed, StringComparison.OrdinalIgnoreCase);
            if (match)
                return true;
        }
        return false;
    }

    // One GET with its redirects. The answer's RequestMessage says which address gave it.
    public static async Task<HttpResponseMessage> Send(HttpClient client, Uri address, string[] hosts, long from, CancellationToken stop)
    {
        for (int redirects = 0; ; redirects++)
        {
            if (!IsAllowed(address, hosts))
                throw new ModelDownloadException("net", "The download pointed to an address that is not allowed.");
            var request = new HttpRequestMessage(HttpMethod.Get, address);
            if (from > 0)
                request.Headers.Range = new RangeHeaderValue(from, null);
            var answer = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stop).ConfigureAwait(false);
            answer.RequestMessage = request;
            int status = (int)answer.StatusCode;
            if (status != 301 && status != 302 && status != 303 && status != 307 && status != 308)
                return answer;
            Uri next = answer.Headers.Location;
            answer.Dispose();
            if (next == null || redirects >= MaxRedirects)
                throw new ModelDownloadException("net", "The server redirected too often.");
            address = next.IsAbsoluteUri ? next : new Uri(address, next);
        }
    }

    public static async Task Get(
        string url,
        string sha256,
        long size,
        string target,
        IProgress<long> progress,
        CancellationToken stop,
        Func<HttpMessageHandler> handler = null,
        string[] hosts = null
    )
    {
        hosts ??= HuggingFaceHosts;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var address) || !IsAllowed(address, hosts))
            throw new ModelDownloadException("net", "This address is not allowed for downloads.");
        if (!IsSha256(sha256))
            throw new ModelDownloadException("changed", "This file has no checksum, so it was not loaded.");
        if (size <= 0 || size > MaxBytes)
            throw new ModelDownloadException("limit", "The size of this file cannot be accepted.");
        if (!SafePath.IsPlainFilePath(target))
            throw new ModelDownloadException("path", "The file cannot be saved at this place.");
        string dir = Path.GetDirectoryName(target),
            part = target + Part;
        try
        {
            if (new DirectoryInfo(dir).LinkTarget != null)
                throw new ModelDownloadException("path", "The download folder is a link, so it was not used.");
            Directory.CreateDirectory(dir);
            if (IsLink(target) || IsLink(part) || Directory.Exists(target) || Directory.Exists(part))
                throw new ModelDownloadException("path", "Something else is in the place of the download.");
            if (File.Exists(target) && new FileInfo(target).Length == size && await Matches(target, sha256, stop).ConfigureAwait(false))
            {
                progress?.Report(size);
                return;
            }
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            throw Local(dir, e);
        }

        using var client = Client(handler);
        bool startedAgain = false;
        int failures = 0;
        for (int attempt = 1; ; attempt++)
        {
            stop.ThrowIfCancellationRequested();
            long had = Length(part);
            if (had > size)
            {
                Delete(part);
                had = 0;
            }
            if (had < size)
            {
                try
                {
                    await Load(client, address, hosts, part, had, size, progress, stop).ConfigureAwait(false);
                }
                catch (Again e)
                {
                    failures = Length(part) > had ? 1 : failures + 1;
                    if (failures >= MaxFailures || attempt >= MaxAttempts)
                        throw new ModelDownloadException("net", "The connection kept breaking.", e.InnerException);
                    await Task.Delay(RetryWait, stop).ConfigureAwait(false);
                    continue;
                }
            }
            progress?.Report(size);
            try
            {
                if (await Matches(part, sha256, stop).ConfigureAwait(false))
                {
                    if (IsLink(target))
                        throw new ModelDownloadException("path", "Something else is in the place of the download.");
                    File.Move(part, target, true);
                    return;
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                throw Local(dir, e);
            }
            Delete(part);
            // an older part file under the same name can be the reason: one more try from the first byte
            if (had == 0 || startedAgain)
                throw new ModelDownloadException("changed", "The file does not match its checksum, so it was not used.");
            startedAgain = true;
        }
    }

    // Removes what an unfinished download of this target left behind.
    public static void Discard(string target)
    {
        if (SafePath.IsPlainFilePath(target))
            Delete(target + Part);
    }

    static async Task Load(
        HttpClient client,
        Uri address,
        string[] hosts,
        string part,
        long had,
        long size,
        IProgress<long> progress,
        CancellationToken stop
    )
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(Stall);
        HttpResponseMessage answer;
        try
        {
            answer = await Send(client, address, hosts, had, limit.Token).ConfigureAwait(false);
            limit.CancelAfter(Timeout.InfiniteTimeSpan);
        }
        catch (Exception e) when (IsLost(e, stop))
        {
            throw new Again(e);
        }
        using (answer)
        {
            int status = (int)answer.StatusCode;
            bool first = answer.RequestMessage.RequestUri.IdnHost == address.IdnHost;
            if (status == 401 || status == 403 && first)
                throw new ModelDownloadException("gated", "This model can only be loaded with an account.");
            if (status == 404 || status == 410)
                throw new ModelDownloadException("gone", "The file is no longer there.");
            if (status == 429)
                throw new ModelDownloadException("limit", "The server asks to wait before more downloads.");
            if (status == 416)
            {
                Delete(part);
                throw new Again();
            }
            // 403 after a redirect is a signed address that ran out: the next try gets a new one
            if (status == 403 || status == 408 || status >= 500)
                throw new Again();
            if (status != 200 && status != 206 || answer.Content.Headers.ContentEncoding.Count > 0)
                throw new ModelDownloadException("net", "The server did not send the file.");
            var length = answer.Content.Headers.ContentLength;
            if (status == 206)
            {
                var range = answer.Content.Headers.ContentRange;
                if (had == 0 || range == null || range.Unit != "bytes" || range.From != had)
                {
                    Delete(part);
                    throw new Again();
                }
                if (range.Length != size || range.To != size - 1 || length != null && length != size - had)
                {
                    Delete(part);
                    throw new ModelDownloadException("changed", "The file on the server is not the one that was chosen.");
                }
            }
            else
            {
                had = 0; // the whole file again
                if (length != null && length != size)
                    throw new ModelDownloadException("changed", "The file on the server is not the one that was chosen.");
            }
            await Store(answer, part, had, size, progress, stop).ConfigureAwait(false);
        }
    }

    static async Task Store(HttpResponseMessage answer, string part, long had, long size, IProgress<long> progress, CancellationToken stop)
    {
        string dir = Path.GetDirectoryName(part);
        FileStream file;
        try
        {
            if (had == 0)
                Delete(part); // before the space check, so that its bytes count as free
            if (FreeSpace(dir) < size - had + SpareBytes)
                throw new ModelDownloadException("space", "There is not enough free space on the disk.");
            file = new FileStream(part, had > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            throw Local(dir, e);
        }
        bool tooLong = false;
        using (file)
        {
            var buffer = new byte[BufferBytes];
            long done = had,
                reported = Environment.TickCount64;
            Stream body = null;
            try
            {
                while (true)
                {
                    int count;
                    try
                    {
                        body ??= await answer.Content.ReadAsStreamAsync(stop).ConfigureAwait(false);
                        count = await body.ReadAsync(buffer, 0, buffer.Length, stop).WaitAsync(Stall, stop).ConfigureAwait(false);
                    }
                    catch (Exception e) when (IsLost(e, stop))
                    {
                        throw new Again(e);
                    }
                    if (count == 0)
                        break;
                    if (count > size - done)
                    {
                        tooLong = true;
                        break;
                    }
                    try
                    {
                        await file.WriteAsync(buffer, 0, count, stop).ConfigureAwait(false);
                    }
                    catch (IOException e)
                    {
                        throw Local(dir, e);
                    }
                    done += count;
                    if (Environment.TickCount64 - reported >= ReportMs)
                    {
                        reported = Environment.TickCount64;
                        progress?.Report(done);
                    }
                }
            }
            finally
            {
                body?.Dispose();
            }
            if (!tooLong && done < size)
                throw new Again();
        }
        if (tooLong)
        {
            Delete(part);
            throw new ModelDownloadException("changed", "The server sent more than the file holds.");
        }
    }

    static bool IsLost(Exception e, CancellationToken stop)
    {
        return !stop.IsCancellationRequested
            && (e is HttpRequestException || e is IOException || e is TimeoutException || e is OperationCanceledException);
    }

    static ModelDownloadException Local(string dir, Exception e)
    {
        bool full = false;
        try
        {
            full = FreeSpace(dir) < SpareBytes;
        }
        catch (Exception x) when (x is IOException || x is UnauthorizedAccessException || x is ArgumentException) { } // unknown
        return full
            ? new ModelDownloadException("space", "There is not enough free space on the disk.", e)
            : new ModelDownloadException("path", "The file could not be written.", e);
    }

    public static bool IsSha256(string text)
    {
        return text != null && text.Length == 64 && IsHex(text);
    }

    internal static bool IsHex(string text)
    {
        foreach (char c in text)
            if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'f' || c >= 'A' && c <= 'F'))
                return false;
        return true;
    }

    static async Task<bool> Matches(string file, string sha256, CancellationToken stop)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, BufferBytes, true);
        byte[] found = await SHA256.HashDataAsync(stream, stop).ConfigureAwait(false);
        return Convert.ToHexString(found).Equals(sha256, StringComparison.OrdinalIgnoreCase);
    }

    static bool IsLink(string path)
    {
        return new FileInfo(path).LinkTarget != null;
    }

    static long Length(string file)
    {
        var info = new FileInfo(file);
        return info.Exists ? info.Length : 0;
    }

    static void Delete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { } // the next write says what is wrong
    }
}
