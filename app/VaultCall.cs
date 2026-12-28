using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// One request with a saved key. The address was checked by VaultCore.Target. No redirect is followed: it could lead the key to
// another place. The answer has a limit and never contains the key.
static class VaultCall
{
    const int MaxAnswer = 1024 * 1024,
        SecondsMax = 30;

    static readonly Lazy<HttpClient> https = new Lazy<HttpClient>(() => Client(true)),
        plain = new Lazy<HttpClient>(() => Client(false)); // a proxy would read the key of an http address

    static HttpClient Client(bool proxy)
    {
        return new HttpClient(
            new SocketsHttpHandler
            {
                UseProxy = proxy,
                AllowAutoRedirect = false,
                UseCookies = false,
                AutomaticDecompression = System.Net.DecompressionMethods.All,
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                MaxResponseHeadersLength = 64,
            }
        )
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
    }

    public sealed class Answer
    {
        public int Status;
        public string Type,
            Text,
            Problem; // "connect", "timeout"; null = there is an answer
        public bool Cut;
    }

    public static async Task<Answer> Send(VaultKey key, Uri target, string method, string body, VaultMask mask)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(SecondsMax));
        try
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), target);
            request.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain;q=0.8, */*;q=0.5");
            request.Headers.TryAddWithoutValidation("User-Agent", "Chilli");
            if (key.Value.Length == 0) { } // a test without the key (VaultSetup.cs)
            else if (key.User.Length > 0)
                request.Headers.TryAddWithoutValidation(
                    "Authorization",
                    "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(key.User + ":" + key.Value))
                );
            else if (key.Header.Length > 0)
                request.Headers.TryAddWithoutValidation(key.Header, key.Value);
            else
                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key.Value);
            if (!string.IsNullOrEmpty(body))
                request.Content = new StringContent(body, new UTF8Encoding(false), "application/json");
            using var answer = await (target.Scheme == Uri.UriSchemeHttps ? https : plain)
                .Value.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token)
                .ConfigureAwait(false);
            using var stream = await answer.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
            var bytes = new MemoryStream();
            var part = new byte[16384];
            bool cut = false;
            for (int n; !cut && (n = await stream.ReadAsync(part, limit.Token).ConfigureAwait(false)) > 0; )
            {
                cut = bytes.Length + n > MaxAnswer;
                bytes.Write(part, 0, (int)Math.Min(n, MaxAnswer - bytes.Length));
            }
            string text = mask.Clean(Encoding.UTF8.GetString(bytes.GetBuffer(), 0, (int)bytes.Length));
            // half a key at the cut is no key the mask knows
            if (cut)
                text = text.Substring(0, Math.Max(0, text.Length - Math.Min(text.Length, VaultCore.MaxValue)));
            return new Answer
            {
                Status = (int)answer.StatusCode,
                Type = TextClean.Clean(answer.Content.Headers.ContentType?.MediaType ?? "", 80),
                Text = text,
                Cut = cut,
            };
        }
        catch (OperationCanceledException)
        {
            return new Answer { Problem = "timeout" };
        }
        catch (Exception e) when (e is HttpRequestException || e is IOException)
        {
            return new Answer { Problem = "connect" };
        }
    }
}
