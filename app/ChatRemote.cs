using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

// Reads an answer line by line while it is written
static class LineStream
{
    // got returns false to end it. alive is called with every piece. A line longer than most is an IOException
    public static async Task Read(Stream stream, int most, Func<string, bool> got, Action alive, CancellationToken stop)
    {
        using var line = new MemoryStream();
        var bytes = new byte[16384];
        for (int n; (n = await stream.ReadAsync(bytes, stop).ConfigureAwait(false)) > 0; )
        {
            alive();
            for (int i = 0; i < n; i++)
            {
                if (bytes[i] != (byte)'\n')
                {
                    if (line.Length >= most)
                        throw new IOException("a line is too long");
                    line.WriteByte(bytes[i]);
                    continue;
                }
                string text = Encoding.UTF8.GetString(line.GetBuffer(), 0, (int)line.Length).TrimEnd('\r');
                line.SetLength(0);
                if (!got(text))
                    return;
            }
        }
        // the last line may have no end
        if (line.Length > 0)
            got(Encoding.UTF8.GetString(line.GetBuffer(), 0, (int)line.Length));
    }

    // null = longer than most bytes
    public static async Task<string> All(Stream stream, int most, CancellationToken stop)
    {
        using var all = new MemoryStream();
        var bytes = new byte[16384];
        for (int n; (n = await stream.ReadAsync(bytes, stop).ConfigureAwait(false)) > 0; )
        {
            if (all.Length + n > most)
                return null;
            all.Write(bytes, 0, n);
        }
        return Encoding.UTF8.GetString(all.GetBuffer(), 0, (int)all.Length);
    }
}

// The requests of the chat that leave the engine: the user's own AI services and web search (rules: ChatServices.cs, ChatWeb.cs).
// No redirect is followed, because it could lead the key and the text to another place. Nothing is logged.
static class ChatRemote
{
    const int SilentMs = 180000, // a service that thinks for long may write nothing
        LongestMs = 60 * 60 * 1000,
        ShortMs = 20000,
        FreeMs = 9000, // for each place of the free search
        MaxLine = 1024 * 1024,
        MaxRefusal = 64 * 1024,
        MaxList = 4 * 1024 * 1024,
        MostTries = 6;

    static HttpClient Make(bool home)
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(15),
            MaxResponseHeadersLength = 64,
        };
        if (home)
        {
            handler.UseProxy = false;
            handler.ConnectCallback = ConnectHome;
        }
        return new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    static readonly Lazy<HttpClient> far = new Lazy<HttpClient>(() => Make(false)),
        near = new Lazy<HttpClient>(() => Make(true));

    // Without https the text may only go to this computer or the network at home, whatever the name leads to today
    static async ValueTask<Stream> ConnectHome(SocketsHttpConnectionContext c, CancellationToken stop)
    {
        var all = await Dns.GetHostAddressesAsync(c.DnsEndPoint.Host, stop).ConfigureAwait(false);
        var home = all.Where(ChatServices.IsPrivate).ToArray();
        if (home.Length == 0)
            throw new HttpRequestException("not an address of this network");
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(home, c.DnsEndPoint.Port, stop).ConfigureAwait(false);
            return new NetworkStream(socket, true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    static Task<HttpResponseMessage> Send(HttpRequestMessage request, CancellationToken stop)
    {
        request.Headers.TryAddWithoutValidation("User-Agent", "Chilli");
        var client = request.RequestUri.Scheme == Uri.UriSchemeHttps ? far : near;
        return client.Value.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stop);
    }

    static HttpRequestMessage Request(HttpMethod method, string url, string key, string body)
    {
        var request = new HttpRequestMessage(method, url);
        if (key.Length > 0)
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
        if (body != null)
            request.Content = new StringContent(body, new UTF8Encoding(false), "application/json");
        return request;
    }

    // What a service says is shown, so a key it repeats is taken out
    static string Shown(string said, string key)
    {
        const int Most = 300;
        if (key.Length > 0)
            said = said.Replace(key, "…", StringComparison.Ordinal);
        return ChatCore.Cut(said, Most);
    }

    static bool IsNetTrouble(Exception e, CancellationToken stop)
    {
        // the third and fourth: packed data that is broken
        return e is HttpRequestException
            || e is IOException
            || e is InvalidDataException
            || e is InvalidOperationException
            || e is SocketException
            || e is OperationCanceledException && !stop.IsCancellationRequested;
    }

    // One answer, handed on in parts; got returns false to end it. false = the conversation does not fit
    public static async Task<bool> Chat(ChatService service, JsonObject body, Func<ChatPart, bool> got, CancellationToken stop)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        long end = Environment.TickCount64 + LongestMs;
        void Alive()
        {
            if (Environment.TickCount64 < end)
                limit.CancelAfter(SilentMs);
        }
        bool any = false;
        try
        {
            for (int turn = 0; ; turn++)
            {
                Alive();
                using var request = Request(HttpMethod.Post, service.Url + "/chat/completions", service.Key, body.ToJsonString());
                using var answer = await Send(request, limit.Token).ConfigureAwait(false);
                using var stream = await answer.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
                if (!answer.IsSuccessStatusCode)
                {
                    int status = (int)answer.StatusCode;
                    string said = ChatServices.Said(await LineStream.All(stream, MaxRefusal, limit.Token).ConfigureAwait(false));
                    string code = ChatServices.Refusal(status, said);
                    if (code == "long")
                        return false;
                    if ((status == 400 || status == 422) && turn < MostTries && ChatServices.Lighter(body, said))
                        continue;
                    throw new ChatServiceException(code, Shown(said, service.Key));
                }
                bool done = false,
                    read = false,
                    reason = false;
                await LineStream
                    .Read(
                        stream,
                        MaxLine,
                        line =>
                        {
                            if (line.StartsWith("data:", StringComparison.Ordinal) && line.AsSpan(5).Trim().SequenceEqual("[DONE]"))
                            {
                                done = true;
                                // a service that gives no reason has still finished
                                if (read && !reason)
                                    got(new ChatPart { End = "stop" });
                                return false;
                            }
                            var part = ChatCore.Part(line);
                            if (part == null)
                                return true;
                            if (part.Failed)
                                throw new ChatServiceException(
                                    ChatServices.Refusal(400, part.Said) == "long" ? "long" : "svcrefused",
                                    Shown(part.Said, service.Key)
                                );
                            read = true;
                            reason |= !string.IsNullOrEmpty(part.End);
                            done |= part.End != null;
                            any |= part.Text.Length + part.Thought.Length > 0;
                            if (got(part))
                                return true;
                            done = true;
                            return false;
                        },
                        Alive,
                        limit.Token
                    )
                    .ConfigureAwait(false);
                return done ? true : throw new ChatServiceException(read ? "svccut" : "svcanswer");
            }
        }
        catch (Exception e) when (IsNetTrouble(e, stop))
        {
            throw new ChatServiceException(
                any ? "svccut"
                : e is OperationCanceledException ? "svcslow"
                : "svcconnect"
            );
        }
    }

    // The names of the models a service offers
    public static async Task<List<string>> Models(string url, string key, CancellationToken stop)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(ShortMs);
        try
        {
            using var request = Request(HttpMethod.Get, url + "/models", key, null);
            using var answer = await Send(request, limit.Token).ConfigureAwait(false);
            using var stream = await answer.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
            if (!answer.IsSuccessStatusCode)
            {
                string said = ChatServices.Said(await LineStream.All(stream, MaxRefusal, limit.Token).ConfigureAwait(false));
                int status = (int)answer.StatusCode;
                throw new ChatServiceException(status == 404 ? "svcnolist" : ChatServices.Refusal(status, said), Shown(said, key));
            }
            var names = ChatServices.ModelNames(await LineStream.All(stream, MaxList, limit.Token).ConfigureAwait(false));
            return names != null && names.Count > 0 ? names : throw new ChatServiceException("svcnolist");
        }
        catch (Exception e) when (IsNetTrouble(e, stop))
        {
            throw new ChatServiceException(e is OperationCanceledException ? "svcslow" : "svcconnect");
        }
    }

    // Only the question goes out, or the words the model wrote for it (ChatWeb.WordsChat)
    public static async Task<List<ChatFound>> Search(ChatWebChoice web, string question, CancellationToken stop)
    {
        string problem = ChatServices.WebProblem(web);
        if (problem != null)
            throw new ChatServiceException(problem);
        if (web.Provider != "free")
            return await SearchAt(web.Provider, web, question, ShortMs, stop).ConfigureAwait(false);
        // one after the other, and only until one has something: the question goes to no more places than needed
        string trouble = "webconnect";
        bool answered = false;
        foreach (string place in ChatWeb.FreePlaces)
            try
            {
                var found = await SearchAt(place, web, question, FreeMs, stop).ConfigureAwait(false);
                if (found.Count > 0)
                    return found;
                answered = true;
            }
            catch (ChatServiceException e)
            {
                if (e.Code != "webconnect")
                    trouble = "webfree";
            }
        return answered ? new List<ChatFound>() : throw new ChatServiceException(trouble);
    }

    static async Task<List<ChatFound>> SearchAt(string provider, ChatWebChoice web, string question, int most, CancellationToken stop)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(most);
        try
        {
            using var request = provider switch
            {
                "you" => Request(HttpMethod.Post, ChatWeb.YouUrl, "", ChatWeb.YouBody(question)),
                "exa" => Request(HttpMethod.Post, ChatWeb.ExaUrl, "", ChatWeb.ExaBody(question)),
                "wikipedia" => Request(HttpMethod.Get, ChatWeb.WikiUrl(question), "", null),
                "tavily" => Request(HttpMethod.Post, "https://api.tavily.com/search", web.Tavily, ChatWeb.TavilyBody(question)),
                "brave" => Request(HttpMethod.Get, ChatWeb.BraveUrl(question), "", null),
                _ => Request(HttpMethod.Get, ChatWeb.SearxUrl(web.Url, question), "", null),
            };
            request.Headers.TryAddWithoutValidation("Accept", provider is "you" or "exa" ? "application/json, text/event-stream" : "application/json");
            if (provider == "brave")
                request.Headers.TryAddWithoutValidation("X-Subscription-Token", web.Brave);
            using var answer = await Send(request, limit.Token).ConfigureAwait(false);
            if (!answer.IsSuccessStatusCode)
                throw new ChatServiceException(WebRefusal(provider, (int)answer.StatusCode));
            using var stream = await answer.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
            string text = await LineStream.All(stream, MaxList, limit.Token).ConfigureAwait(false);
            // SearXNG without its JSON format can answer with a page
            return ChatWeb.Results(provider, text) ?? throw new ChatServiceException(provider == "searxng" ? "webformat" : "webanswer");
        }
        catch (Exception e) when (IsNetTrouble(e, stop))
        {
            throw new ChatServiceException("webconnect");
        }
    }

    public static string WebRefusal(string provider, int status)
    {
        if (provider == "searxng")
            return status == 403 ? "webformat"
                : status == 429 ? "weblimit"
                : "webanswer";
        return status switch
        {
            401 or 403 or 422 => "webkey", // Brave says 422 for a wrong key
            402 or 429 or 432 or 433 => "weblimit",
            _ => "webanswer",
        };
    }
}
