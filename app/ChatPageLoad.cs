using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

// Opens the pages the user linked in a question (rules: ChatPage.cs). Only https, only the open internet, no cookies, no keys,
// and nothing about the user. A page can lead to another address, so each step is checked like the first. Nothing is logged.
static class ChatPageLoad
{
    const int LongestMs = 15000, // for one way with all its redirects
        MostSteps = 5,
        BestMs = 7000;

    // What one request brought. Body is null when it was not worth reading
    public sealed class Answer
    {
        public int Status;
        public string Location,
            Type,
            Charset;
        public long Length = -1;
        public byte[] Body;
    }

    sealed class ClosedAddress : Exception { }

    static readonly Lazy<HttpClient> client = new Lazy<HttpClient>(() =>
        new HttpClient(
            new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                UseProxy = false, // behind a proxy the address could not be checked
                AutomaticDecompression = DecompressionMethods.All,
                PooledConnectionLifetime = TimeSpan.FromMinutes(1),
                ConnectTimeout = TimeSpan.FromSeconds(10),
                MaxResponseHeadersLength = 64,
                ConnectCallback = Connect,
            }
        )
        {
            Timeout = Timeout.InfiniteTimeSpan,
        }
    );

    // The name is looked up here and the connection goes to exactly these addresses, so a name cannot change its mind in between
    static async ValueTask<Stream> Connect(SocketsHttpConnectionContext c, CancellationToken stop)
    {
        var all = await Dns.GetHostAddressesAsync(c.DnsEndPoint.Host, stop).ConfigureAwait(false);
        if (all.Length == 0 || c.DnsEndPoint.Port != 443 || !all.All(ChatPage.IsPublic))
            throw new ClosedAddress();
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(all, c.DnsEndPoint.Port, stop).ConfigureAwait(false);
            return new NetworkStream(socket, true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    // Is the name one of the open internet? Asked before an address is given to somebody else
    static async Task<bool> IsOpen(string host, CancellationToken stop)
    {
        try
        {
            var all = await Dns.GetHostAddressesAsync(host, stop).ConfigureAwait(false);
            return all.Length > 0 && all.All(ChatPage.IsPublic);
        }
        catch (Exception e) when (e is SocketException || e is ArgumentException)
        {
            return false;
        }
    }

    // How a page is asked for; the tests put their own in
    public sealed class Net
    {
        public Func<Uri, CancellationToken, Task<Answer>> Get;
        public Func<string, CancellationToken, Task<bool>> IsOpen;
        public int LongestMs = ChatPageLoad.LongestMs,
            JinaMs = 25000;
        public bool Alone; // no other service is asked when a page cannot be read
    }

    static readonly Net open = new Net { Get = Get, IsOpen = IsOpen },
        quick = new Net
        {
            Get = Get,
            IsOpen = IsOpen,
            LongestMs = 5000,
            Alone = true,
        };

    // The best results of a search: only their sites are asked, and a slow one is left out
    public static async Task<List<ChatPageText>> Best(IEnumerable<string> urls, CancellationToken stop)
    {
        async Task<ChatPageText> InTime(string url)
        {
            var page = One(url, quick, stop);
            return await Task.WhenAny(page, Task.Delay(BestMs, stop)).ConfigureAwait(false) == page
                ? await page.ConfigureAwait(false)
                : ChatPage.Missing(new ChatPageText { Url = url }, "answer");
        }
        var all = await Task.WhenAll(urls.Take(ChatWeb.MostOpened).Select(InTime)).ConfigureAwait(false);
        stop.ThrowIfCancellationRequested();
        return all.ToList();
    }

    public static async Task<List<ChatPageText>> All(IEnumerable<string> urls, CancellationToken stop)
    {
        return (await Task.WhenAll(urls.Take(ChatPage.MostLinks).Select(u => One(u, open, stop))).ConfigureAwait(false)).ToList();
    }

    // The first way that gives real content wins: the site's own open door, the page itself, then Jina AI
    public static async Task<ChatPageText> One(string url, Net net, CancellationToken stop)
    {
        var link = ChatPage.LinkOk(url);
        if (link == null)
            return ChatPage.Missing(new ChatPageText { Url = url }, "address");
        ChatPageText best = null;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(net.LongestMs);
            best = await ChatPageRoutes.Read(link, async (at, raw) => await Fetch(at, net, raw, limit.Token, stop).ConfigureAwait(false)).ConfigureAwait(false);
        }
        catch (Exception e) when (e is System.Text.Json.JsonException || e is InvalidOperationException || e is FormatException || e is ArgumentException || e is UriFormatException)
        {
            // the site changed its answer: the page itself is next
        }
        if (best is { Part: false })
            return best;
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(stop))
        {
            limit.CancelAfter(net.LongestMs);
            var own = await Fetch(url, net, false, limit.Token, stop).ConfigureAwait(false);
            if (own.Why == null && !own.Part || own.Why is "address" or "gone" or "kind" or "large" or "login")
                return own.Why != null && best != null ? best : own;
            if (best == null || own.Why == null && own.Text.Length > best.Text.Length)
                best = own;
        }
        if (ChatPageRoutes.IsClosed(link))
            return best.Why is "answer" or null ? best : ChatPage.Missing(best, "login");
        if (net.Alone || !ChatPage.MayPassOn(link) || !await net.IsOpen(link.DnsSafeHost, stop).ConfigureAwait(false))
            return best;
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(stop))
        {
            limit.CancelAfter(net.JinaMs);
            best.Via = ChatPage.JinaName; // it gets the address now, whatever it answers
            var got = await Fetch("https://" + ChatPage.JinaHost + "/" + link.GetComponents(UriComponents.HttpRequestUrl, UriFormat.UriEscaped), net, true, limit.Token, stop).ConfigureAwait(false);
            if (got.Why != null)
                return best;
            var read = ChatPage.FromJina(link, got.Text);
            if (read.Why == null && (best.Why != null || read.Text.Length > best.Text.Length))
                return read;
            // a browser saw no more than Chilli did: then this is the page
            best.Part &= read.Why != null;
            return best;
        }
    }

    // One address with its redirects. raw: the text as it came, for data
    static async Task<ChatPageText> Fetch(string url, Net net, bool raw, CancellationToken limit, CancellationToken stop)
    {
        var page = new ChatPageText { Url = url };
        Uri asked = ChatPage.LinkOk(url),
            at = asked;
        if (at == null)
            return ChatPage.Missing(page, "address");
        try
        {
            for (int step = 0; ; step++)
            {
                if (IPAddress.TryParse(at.DnsSafeHost, out var ip) && !ChatPage.IsPublic(ip))
                    return ChatPage.Missing(page, "address");
                var answer = await net.Get(at, limit).ConfigureAwait(false);
                if (answer.Status is 301 or 302 or 303 or 307 or 308)
                {
                    var next = ChatPage.Next(at, answer.Location);
                    if (next == null || step >= MostSteps)
                        return ChatPage.Missing(page, "moved");
                    at = next;
                    continue;
                }
                if (answer.Status != 200)
                    return ChatPage.Missing(page, ChatPage.Refusal(answer.Status));
                if (ChatPage.LeadsToLogin(asked, at))
                    return ChatPage.Missing(page, "login");
                if (answer.Length > ChatPage.RefusedBytes)
                    return ChatPage.Missing(page, "large");
                byte[] body = answer.Body ?? Array.Empty<byte>();
                if (!raw)
                    return ChatPage.Read(at, answer.Type, answer.Charset, body);
                page.Text = ChatPage.Decode(body, answer.Charset, false);
                return page;
            }
        }
        catch (Exception e) when (e is ClosedAddress || e.InnerException is ClosedAddress)
        {
            return ChatPage.Missing(page, "address");
        }
        catch (Exception e)
            when (e is HttpRequestException
                || e is IOException
                || e is InvalidDataException
                || e is InvalidOperationException
                || e is SocketException
                || e is OperationCanceledException && !stop.IsCancellationRequested
            )
        {
            return ChatPage.Missing(page, "answer");
        }
    }

    static async Task<Answer> Get(Uri url, CancellationToken stop)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (compatible; Chilli)");
        request.Headers.TryAddWithoutValidation("Accept", "text/html, application/xhtml+xml, text/plain;q=0.9, application/json;q=0.8, */*;q=0.1");
        if (url.Host == ChatPage.JinaHost)
        {
            request.Headers.TryAddWithoutValidation("x-no-cache", "true"); // a fresh copy, and with the next line none is kept
            request.Headers.TryAddWithoutValidation("DNT", "1");
        }
        using var got = await client.Value.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stop).ConfigureAwait(false);
        MediaTypeHeaderValue type = got.Content.Headers.ContentType;
        var answer = new Answer
        {
            Status = (int)got.StatusCode,
            Location = got.Headers.Location?.OriginalString,
            Type = type?.MediaType,
            Charset = type?.CharSet,
            Length = got.Content.Headers.ContentLength ?? -1,
        };
        if (answer.Status != 200 || answer.Length > ChatPage.RefusedBytes)
            return answer;
        using var stream = await got.Content.ReadAsStreamAsync(stop).ConfigureAwait(false);
        using var all = new MemoryStream();
        var bytes = new byte[16384];
        // the start of a long page is enough; a PDF cannot be read without its end
        int most = answer.Type == "application/pdf" ? ChatPage.RefusedBytes : ChatPage.MostBytes;
        for (int n; all.Length < most && (n = await stream.ReadAsync(bytes, stop).ConfigureAwait(false)) > 0; )
            all.Write(bytes, 0, (int)Math.Min(n, most - all.Length));
        answer.Body = all.ToArray();
        return answer;
    }
}
