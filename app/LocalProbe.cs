using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

// Asks the model programs on this computer what they have. Only 127.0.0.1, only after a click or for a saved local session.
// A program is recognised by its answer, never by its port. No window code.

sealed class LocalServer
{
    public string Kind; // null = nothing Chilli knows
    public int Port;
    public string State = "none"; // ok, key (asks for a key), other (some program answers), none
    public List<LocalModel> Models = new List<LocalModel>();
}

static class LocalProbe
{
    // Ollama, LM Studio, llama.cpp and llama.cpp before October 2026
    public static readonly int[] UsualPorts = { 11434, 1234, 9931, 8080 };

    const int ConnectMs = 400,
        ServerMs = 2000,
        DetailsMs = 3000,
        LoadMs = 5 * 60000,
        MaxAnswerBytes = 1 << 20,
        MaxDetails = 40,
        DetailsAtOnce = 4;

    static readonly Lazy<HttpClient> Http = new Lazy<HttpClient>(
        () =>
            new HttpClient(
                new SocketsHttpHandler
                {
                    UseProxy = false,
                    AllowAutoRedirect = false,
                    UseCookies = false,
                    ConnectTimeout = TimeSpan.FromMilliseconds(ConnectMs),
                    PooledConnectionIdleTimeout = TimeSpan.FromSeconds(5),
                }
            )
            {
                Timeout = Timeout.InfiniteTimeSpan, // every call has its own limit
            }
    );

    // status 0 = no answer; text null = not a usable answer
    static async Task<(int status, string text)> Ask(int port, string path, CancellationToken stop, object body = null)
    {
        try
        {
            using var request = new HttpRequestMessage(
                body == null ? HttpMethod.Get : HttpMethod.Post,
                new UriBuilder("http", IPAddress.Loopback.ToString(), port, path).Uri
            );
            if (body != null)
                request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            using var answer = await Http.Value.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stop).ConfigureAwait(false);
            if (answer.StatusCode != HttpStatusCode.OK)
                return ((int)answer.StatusCode, null);
            using var stream = await answer.Content.ReadAsStreamAsync(stop).ConfigureAwait(false);
            return (200, await ReadLimited(stream, stop).ConfigureAwait(false));
        }
        catch (Exception e) when (e is HttpRequestException || e is OperationCanceledException || e is IOException)
        {
            return (0, null);
        }
    }

    static async Task<string> ReadLimited(Stream stream, CancellationToken stop)
    {
        using var all = new MemoryStream();
        var part = new byte[16384];
        for (int n; (n = await stream.ReadAsync(part, stop).ConfigureAwait(false)) > 0; )
        {
            if (all.Length + n > MaxAnswerBytes)
                return null;
            all.Write(part, 0, n);
        }
        return Encoding.UTF8.GetString(all.GetBuffer(), 0, (int)all.Length);
    }

    public static async Task<List<LocalServer>> FindAll(IEnumerable<int> ports, CancellationToken stop)
    {
        var found = await Task.WhenAll(ports.Distinct().Select(p => Look(p, stop))).ConfigureAwait(false);
        return found.Where(s => s.State != "none").ToList();
    }

    public static async Task<LocalServer> Look(int port, CancellationToken stop)
    {
        var server = new LocalServer { Port = port };
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(ServerMs);
        bool wantsKey = false;

        async Task<string> Get(string path)
        {
            var (status, text) = await Ask(port, path, limit.Token).ConfigureAwait(false);
            wantsKey |= status == 401 || status == 403;
            if (status != 0 && server.State == "none")
                server.State = "other";
            return text;
        }

        void Known(string kind, List<LocalModel> models)
        {
            server.Kind = kind;
            server.State = "ok";
            server.Models = models;
        }

        string version = await Get("/api/version").ConfigureAwait(false);
        if (server.State == "none")
            return server;
        if (version != null && LocalModels.IsOllama(version))
        {
            var models = LocalModels.OllamaTags(await Get("/api/tags").ConfigureAwait(false));
            if (models == null)
                return server;
            LocalModels.OllamaLoaded(models, await Get("/api/ps").ConfigureAwait(false));
            Known(LocalModels.Ollama, await OllamaDetails(port, models, stop).ConfigureAwait(false));
            return server;
        }
        var studio = LocalModels.LmStudioModels(await Get("/api/v1/models").ConfigureAwait(false));
        if (studio != null)
        {
            Known(LocalModels.LmStudio, studio);
            return server;
        }
        var llama = LocalModels.LlamaModels(await Get("/v1/models").ConfigureAwait(false));
        if (llama != null)
        {
            // with several models this question would load one
            if (llama.Count == 1)
                LocalModels.LlamaProps(llama[0], await Get("/props").ConfigureAwait(false));
            Known(LocalModels.LlamaCpp, llama);
            return server;
        }
        if (wantsKey)
            server.State = "key";
        return server;
    }

    static async Task<List<LocalModel>> OllamaDetails(int port, List<LocalModel> models, CancellationToken stop)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(DetailsMs);
        using var gate = new SemaphoreSlim(DetailsAtOnce);
        var keep = await Task.WhenAll(
                models.Select(
                    async (model, i) =>
                    {
                        if (i >= MaxDetails)
                            return true;
                        await gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
                        try
                        {
                            var (_, text) = await Ask(port, "/api/show", limit.Token, new { model = model.Name }).ConfigureAwait(false);
                            return LocalModels.OllamaShow(model, text);
                        }
                        finally
                        {
                            gate.Release();
                        }
                    }
                )
            )
            .ConfigureAwait(false);
        return models.Where((_, i) => keep[i]).ToList();
    }

    // Ollama says the context of a model only once it is loaded. An empty request loads it, as its own programs do
    static async Task<int> LoadOllama(int port, LocalModel model, CancellationToken stop)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(LoadMs);
        await Ask(port, "/api/generate", limit.Token, new { model = model.Name, stream = false }).ConfigureAwait(false);
        var (_, text) = await Ask(port, "/api/ps", limit.Token).ConfigureAwait(false);
        LocalModels.OllamaLoaded(new List<LocalModel> { model }, text);
        return model.Context;
    }

    // Everything that must be true before a session starts. problem = a short code, or null. The context is filled in.
    // load = the model may be loaded to learn its context (a click), otherwise only the server and the name are checked.
    public static async Task<string> Check(LocalStart start, bool load, CancellationToken stop)
    {
        var server = await Look(start.Port, stop).ConfigureAwait(false);
        if (server.State != "ok" || server.Kind != start.Server)
            return "down";
        var model = LocalModels.Find(server.Models, start.Model);
        if (model == null)
            return "gone";
        start.Model = model.Name;
        string problem = LocalModels.Problem(start.Agent, start.Server, start.Port, model.Name, model.Tools);
        if (problem != null)
            return problem;
        if (model.Context == 0 && load && start.Server == LocalModels.Ollama)
            await LoadOllama(start.Port, model, stop).ConfigureAwait(false);
        if (model.Context > 0)
            start.Context = model.Context;
        return null;
    }
}
