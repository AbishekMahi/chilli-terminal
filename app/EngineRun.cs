using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

// Runs the built-in engine: start, find again, switch the model, stop. Rules are in EngineCore.cs. No window code.
// The engine outlives the window, as the sessions that use it do. It listens on this computer only and asks for a key.
sealed class EngineException : Exception
{
    public readonly string Code; // the page has the sentences

    public EngineException(string code)
        : base("engine: " + code)
    {
        Code = code;
    }
}

static class EngineRun
{
    const int StartMs = 20000,
        AnswerMs = 5000,
        LoadMs = 5 * 60000,
        PollMs = 150,
        StopMs = 5000,
        IdleMs = 2 * 60000,
        StartSlackMs = 2000,
        SilentMs = 10 * 60000, // a long conversation is read, or a sleeping model loaded, before the first word
        MaxAnswerBytes = 1 << 20;

    static readonly Lazy<HttpClient> Http = new Lazy<HttpClient>(() =>
        new HttpClient(
            new SocketsHttpHandler
            {
                UseProxy = false,
                AllowAutoRedirect = false,
                UseCookies = false,
            }
        )
        {
            Timeout = Timeout.InfiniteTimeSpan, // every call has its own limit
        }
    );

    static async Task<(int status, string text)> Ask(
        EngineRecord r,
        HttpMethod method,
        string path,
        object body,
        int ms,
        CancellationToken stop
    )
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(ms);
        try
        {
            using var request = new HttpRequestMessage(method, "http://127.0.0.1:" + r.Port + path);
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", r.Key);
            if (body != null)
                request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            using var answer = await Http
                .Value.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token)
                .ConfigureAwait(false);
            using var stream = await answer.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
            using var all = new MemoryStream();
            var part = new byte[16384];
            for (int n; (n = await stream.ReadAsync(part, limit.Token).ConfigureAwait(false)) > 0; )
            {
                if (all.Length + n > MaxAnswerBytes)
                    return ((int)answer.StatusCode, null);
                all.Write(part, 0, n);
            }
            return ((int)answer.StatusCode, Encoding.UTF8.GetString(all.GetBuffer(), 0, (int)all.Length));
        }
        catch (Exception e)
            when (e is HttpRequestException || e is IOException || e is OperationCanceledException && !stop.IsCancellationRequested)
        {
            return (0, null);
        }
    }

    // Asks for one answer and hands on each part of it; got returns false to end it. 0 = answered, else the number of tokens of a
    // conversation that does not fit. An ended connection ends the work of the engine too.
    public static async Task<int> Chat(EngineRecord r, string body, Func<ChatPart, bool> got, CancellationToken stop)
    {
        if (!Alive(r))
            throw new EngineException("engine"); // another program may have the port by now: it must not get the text
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(SilentMs);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "http://127.0.0.1:" + r.Port + "/v1/chat/completions");
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", r.Key);
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            using var answer = await Http
                .Value.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token)
                .ConfigureAwait(false);
            using var stream = await answer.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
            using var line = new MemoryStream();
            var bytes = new byte[16384];
            bool ended = false;
            for (int n; (n = await stream.ReadAsync(bytes, limit.Token).ConfigureAwait(false)) > 0; )
            {
                limit.CancelAfter(SilentMs);
                for (int i = 0; i < n; i++)
                {
                    if (bytes[i] != (byte)'\n' || !answer.IsSuccessStatusCode)
                    {
                        if (line.Length >= MaxAnswerBytes)
                            throw new EngineException("engine");
                        line.WriteByte(bytes[i]);
                        continue;
                    }
                    var part = ChatCore.Part(Encoding.UTF8.GetString(line.GetBuffer(), 0, (int)line.Length).TrimEnd('\r'));
                    line.SetLength(0);
                    if (part == null)
                        continue;
                    if (part.Failed)
                        throw new EngineException("engine");
                    ended |= part.End != null;
                    if (!got(part))
                        return 0;
                }
            }
            if (answer.IsSuccessStatusCode)
                return ended ? 0 : throw new EngineException("engine");
            int tokens = ChatCore.TooLong(Encoding.UTF8.GetString(line.GetBuffer(), 0, (int)line.Length));
            return tokens > 0 ? tokens : throw new EngineException("engine");
        }
        catch (Exception e)
            when (e is HttpRequestException || e is IOException || e is OperationCanceledException && !stop.IsCancellationRequested)
        {
            throw new EngineException("engine");
        }
    }

    // The process of the record, or null: same number, same start time and same program, else it is somebody else's
    static Process Own(EngineRecord r)
    {
        if (r == null)
            return null;
        Process p = null;
        try
        {
            p = Process.GetProcessById(r.Pid);
            long started = new DateTimeOffset(p.StartTime).ToUnixTimeMilliseconds();
            if (!p.HasExited && Math.Abs(started - r.Started) <= StartSlackMs && string.Equals(p.MainModule?.FileName, r.Program, Os.Names))
                return p;
        }
        catch (Exception e)
            when (e is ArgumentException
                || e is InvalidOperationException
                || e is System.ComponentModel.Win32Exception
                || e is NotSupportedException
            )
        {
            // ended, or not ours to look at
        }
        p?.Dispose();
        return null;
    }

    public static bool Alive(EngineRecord r)
    {
        using var p = Own(r);
        return p != null;
    }

    static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        try
        {
            return ((IPEndPoint)l.LocalEndpoint).Port;
        }
        finally
        {
            l.Stop();
        }
    }

    static bool Taken(int port)
    {
        try
        {
            var l = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
            l.Start();
            l.Stop();
            return false;
        }
        catch (SocketException)
        {
            return true;
        }
    }

    // before: an engine that ended and whose address running sessions still know; null = a new address and a new key. When
    // another program has the old port, everything is new too: it must not get the key
    public static async Task<EngineRecord> Start(
        string program,
        string presetFile,
        string modelPath,
        int context,
        EngineRecord before,
        CancellationToken stop
    )
    {
        SafeFile.WriteAtomic(presetFile, EngineCore.Preset(modelPath, context));
        string cache = Path.Combine(Path.GetDirectoryName(presetFile), "cache");
        Os.PrivateDir(cache);
        bool again = before != null && EngineCore.KeyOk(before.Key) && !Taken(before.Port);
        var record = new EngineRecord
        {
            Port = again ? before.Port : FreePort(),
            Key = again ? before.Key : EngineCore.NewKey(),
            Program = program,
            Context = context,
        };
        var info = new ProcessStartInfo(program)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(program),
        };
        foreach (string a in EngineCore.Arguments(presetFile, record.Port))
            info.ArgumentList.Add(a);
        foreach (string name in info.Environment.Keys.Where(k => !EngineCore.Inherited(k)).ToList())
            info.Environment.Remove(name);
        foreach (var v in EngineCore.Variables(record.Key, cache))
            info.Environment[v.Key] = v.Value;
        try
        {
            using var p = Process.Start(info);
            record.Pid = p.Id;
            record.Started = new DateTimeOffset(p.StartTime).ToUnixTimeMilliseconds();
            record.Program = p.MainModule?.FileName ?? program; // as the system names it, links resolved
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is InvalidOperationException)
        {
            throw new EngineException("engine");
        }
        try
        {
            long until = Environment.TickCount64 + StartMs;
            while (Environment.TickCount64 < until)
            {
                if (!Alive(record))
                    throw new EngineException("engine");
                // alive after the answer too: else another program on this port gave it
                if ((await Status(record, stop).ConfigureAwait(false)).state != EngineState.None && Alive(record))
                    return record;
                await Task.Delay(PollMs, stop).ConfigureAwait(false);
            }
            throw new EngineException("engine");
        }
        catch
        {
            Stop(record);
            throw;
        }
    }

    public static async Task<(EngineState state, int context)> Status(EngineRecord r, CancellationToken stop)
    {
        var (status, text) = await Ask(r, HttpMethod.Get, "/models", null, AnswerMs, stop).ConfigureAwait(false);
        return status == 200 ? (EngineCore.State(text, out int context), context) : (EngineState.None, 0);
    }

    // A reload cuts off an answer that is being written, so a switch waits for its end
    public static async Task Idle(EngineRecord r, CancellationToken stop)
    {
        long until = Environment.TickCount64 + IdleMs;
        while (true)
        {
            var state = (await Status(r, stop).ConfigureAwait(false)).state;
            if (state == EngineState.None && !Alive(r))
                throw new EngineException("engine");
            // asked of a sleeping or unloaded model, the second question could load it. No answer is no proof of rest
            if (state != EngineState.Loaded && state != EngineState.None)
                return;
            if (state == EngineState.Loaded)
            {
                var (status, text) = await Ask(
                        r,
                        HttpMethod.Get,
                        "/slots?model=" + EngineCore.ModelName + "&autoload=false",
                        null,
                        AnswerMs,
                        stop
                    )
                    .ConfigureAwait(false);
                if (status == 200 && !EngineCore.Working(text))
                    return;
            }
            if (Environment.TickCount64 > until)
                throw new EngineException("busy");
            await Task.Delay(PollMs, stop).ConfigureAwait(false);
        }
    }

    // Puts another file behind the fixed name and waits until it answers. The caller puts the old one back when this fails
    public static async Task Use(EngineRecord r, string presetFile, string modelPath, int context, CancellationToken stop)
    {
        await Idle(r, stop).ConfigureAwait(false);
        SafeFile.WriteAtomic(presetFile, EngineCore.Preset(modelPath, context));
        var (status, _) = await Ask(r, HttpMethod.Get, "/models?reload=1", null, LoadMs, stop).ConfigureAwait(false);
        if (status != 200)
            throw new EngineException("engine");
        await Load(r, stop).ConfigureAwait(false);
        r.Context = context;
    }

    public static async Task Load(EngineRecord r, CancellationToken stop)
    {
        long until = Environment.TickCount64 + LoadMs;
        bool asked = false;
        while (Environment.TickCount64 < until)
        {
            var (state, _) = await Status(r, stop).ConfigureAwait(false);
            if (state == EngineState.Loaded || state == EngineState.Sleeping)
                return;
            // "failed" stays from the last try until a new one starts, so it counts only after our own request
            if (asked && state == EngineState.Failed)
                throw new EngineException("unsupported");
            if (state == EngineState.None && !Alive(r))
                throw new EngineException("engine");
            if (!asked && state != EngineState.Loading && state != EngineState.None)
            {
                var (status, _) = await Ask(r, HttpMethod.Post, "/models/load", new { model = EngineCore.ModelName }, AnswerMs, stop)
                    .ConfigureAwait(false);
                asked = status == 200;
            }
            await Task.Delay(PollMs, stop).ConfigureAwait(false);
        }
        throw new EngineException("engine");
    }

    // Ends the engine and the program that holds the model. Never another process that has the number now
    public static void Stop(EngineRecord r)
    {
        using var p = Own(r);
        if (p == null)
            return;
        try
        {
            p.Kill(true);
            p.WaitForExit(StopMs);
        }
        catch (Exception e) when (e is InvalidOperationException || e is System.ComponentModel.Win32Exception || e is AggregateException)
        {
            // it ended by itself
        }
    }
}
