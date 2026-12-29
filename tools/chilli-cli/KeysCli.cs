using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

// chilli-cli keys. The window decides and asks the owner (app/VaultAgent.cs); PipeAsk talks only to the real window. Values
// come only for "run" and go only into the environment of that one program.
static partial class Cli
{
    const int KeysReplyMs = 8000,
        KeysMaxReply = 8 * 1024 * 1024,
        KeysPollMs = 400,
        KeysBusyMs = 2000,
        KeysBusyTries = 15,
        KeysWaitMs = 150 * 1000;

    static int Keys(List<string> a)
    {
        Dictionary<string, object> request;
        List<string> program;
        string file = null;
        try
        {
            request = KeysRun.Parse(a, Console.In.ReadToEnd, out program);
            if (request == null)
            {
                Console.WriteLine(KeysRun.Usage);
                return a.Count == 0 ? 1 : 0;
            }
            if (program != null)
            {
                file = KeysRun.Find(
                    program[0],
                    Environment.GetEnvironmentVariable("PATH"),
                    Environment.GetEnvironmentVariable("PATHEXT"),
                    !Os.Mac
                );
                if (file == null)
                    return Fail("bad_request", "program not found: " + UiCli.Clean(program[0], 200));
                request["file"] = file;
                request["in"] = Environment.CurrentDirectory;
                if (KeysRun.BatchTrouble(file, program.Skip(1)))
                    return Fail("bad_request", "a .cmd or .bat file cannot get arguments with any of \" % & | < > ^ !");
            }
        }
        catch (ArgumentException ex)
        {
            return Fail("bad_request", ex.Message);
        }
        var data = KeysAsk(request, out string code, out string message);
        if (code != null)
            return Fail(code, message);
        if (program != null)
            return KeysStart(file, program.Skip(1), data.GetProperty("values"));
        if (json)
        {
            Console.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        ok = true,
                        error = (string)null,
                        data,
                    }
                )
            );
            return 0;
        }
        if ((string)request["what"] == "list")
        {
            KeysPrint(data);
            return 0;
        }
        if ((string)request["what"] == "setup")
            return KeysSaved(data);
        int status = data.GetProperty("status").GetInt32();
        Console.WriteLine(KeysRun.Plain(data.GetProperty("text").GetString()));
        if (data.GetProperty("cut").GetBoolean())
            Console.Error.WriteLine("chilli-cli: the answer was longer and is cut here");
        if (status < 400 && status >= 200 && status < 300)
            return 0;
        Console.Error.WriteLine("chilli-cli: the service answered with status " + status);
        if (status == 401)
            Console.Error.WriteLine("chilli-cli: the service refused the key. If it is old or wrong: chilli-cli keys replace " + request["name"]);
        return 1;
    }

    // what the owner did in the box; the words behind each name are the ones of VaultServices.State
    static int KeysSaved(JsonElement data)
    {
        if (data.TryGetProperty("waiting", out _))
        {
            Console.WriteLine("The box is still open in the Chilli window. Tell the owner to paste the key there and to say when it is saved.");
            return 0;
        }
        foreach (var k in data.GetProperty("keys").EnumerateArray())
            Console.WriteLine(
                UiCli.Clean(k.GetProperty("name").GetString(), 100)
                    + "  saved, "
                    + KeysState(k) switch
                    {
                        "works" => "and the service takes it",
                        "refused" => "but the service refused it (401)",
                        "limited" => "the service knows the address but did not allow the test (403); the key may have few rights",
                        "answers" => "the server answers; the first real use shows if the key is right",
                        "address" => "but the address seems wrong (not found, or it leads elsewhere)",
                        "offline" => "but the server could not be reached",
                        "trouble" => "but the server answered with an error",
                        _ => "not tested",
                    }
            );
        return 0;
    }

    // "" from a window that does not know it yet
    static string KeysState(JsonElement k) => k.TryGetProperty("check", out var c) ? c.GetString() : "";

    static void KeysPrint(JsonElement data)
    {
        var keys = data.GetProperty("keys").EnumerateArray().ToList();
        if (keys.Count == 0)
            Console.WriteLine("no keys for this project (the owner adds them in Settings > API keys)");
        foreach (var k in keys)
        {
            string address = k.GetProperty("address").GetString();
            var how = new List<string>();
            if (k.GetProperty("call").GetBoolean())
                how.Add("call");
            if (k.GetProperty("run").GetBoolean())
                how.Add("run");
            Console.WriteLine(
                UiCli.Clean(k.GetProperty("name").GetString(), 100)
                    + "  "
                    + UiCli.Clean(k.GetProperty("service").GetString(), 40)
                    + "  "
                    + string.Join("+", how)
                    + (address.Length > 0 ? "  " + UiCli.Clean(address, 500) : "")
                    + (KeysState(k) == "refused" ? "  (refused by the service: keys replace)" : "")
            );
        }
    }

    // One request, and its result when the window has to ask or to work first
    static JsonElement KeysAsk(Dictionary<string, object> request, out string code, out string message)
    {
        var none = default(JsonElement);
        var time = Stopwatch.StartNew();
        bool told = false;
        for (int busy = 0; ; )
        {
            string line = PipeAsk(UiCli.PipeName(Profile.Name), request, out code, out message, KeysReplyMs, KeysMaxReply);
            if (line == null)
                return none;
            JsonElement data;
            try
            {
                using var d = JsonDocument.Parse(line);
                var r = d.RootElement;
                if (r.GetProperty("ok").ValueKind != JsonValueKind.True)
                {
                    code = UiCli.Clean(r.GetProperty("error").GetString(), 40);
                    message = UiCli.Clean(r.TryGetProperty("message", out var m) ? m.ToString() : "", 500);
                    if (code == "window_busy" && ++busy < KeysBusyTries)
                    {
                        Thread.Sleep(KeysBusyMs);
                        continue;
                    }
                    return none;
                }
                data = r.GetProperty("data").Clone();
            }
            catch (Exception e) when (e is JsonException || e is KeyNotFoundException || e is InvalidOperationException)
            {
                code = "bad_response";
                message = "the answer of the window was not understood (is Chilli older than this chilli-cli?)";
                return none;
            }
            string state = data.TryGetProperty("state", out var s) ? s.GetString() : "done";
            if (state == "done")
                return data;
            if (time.ElapsedMilliseconds > KeysWaitMs)
            {
                code = "timeout";
                message = "no answer in time";
                return none;
            }
            if (state == "asking" && !told)
                Console.Error.WriteLine("chilli-cli: the owner is asked in the Chilli window");
            told |= state == "asking";
            request = new Dictionary<string, object>
            {
                ["op"] = "keys",
                ["what"] = "result",
                ["ticket"] = data.GetProperty("ticket").GetString(),
            };
            Thread.Sleep(KeysPollMs);
        }
    }

    static int KeysStart(string file, IEnumerable<string> arguments, JsonElement values)
    {
        var secrets = values.EnumerateObject().ToDictionary(v => v.Name, v => v.Value.GetString());
        var start = new ProcessStartInfo(file)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
        };
        foreach (string x in arguments)
            start.ArgumentList.Add(x);
        foreach (var x in secrets)
            start.Environment[x.Key] = x.Value;
        // Ctrl+C is for the program; this one waits, so that its last words are cleaned too
        Console.CancelKeyPress += (s, e) => e.Cancel = true;
        try
        {
            using var p = Process.Start(start);
            var parts = new[]
            {
                KeysPass(p.StandardOutput, Console.OpenStandardOutput(), new VaultMask(secrets)),
                KeysPass(p.StandardError, Console.OpenStandardError(), new VaultMask(secrets)),
            };
            p.WaitForExit();
            // a program it left running can hold the output open
            Task.WaitAll(parts, KeysBusyMs);
            return p.ExitCode;
        }
        catch (Exception e) when (e is Win32Exception || e is InvalidOperationException)
        {
            return Fail("internal", "the program could not be started");
        }
    }

    static Task KeysPass(TextReader from, Stream to, VaultMask mask)
    {
        return Task.Run(() =>
        {
            var part = new char[4096];
            using var w = new StreamWriter(to, new UTF8Encoding(false)) { AutoFlush = true };
            try
            {
                for (int n; (n = from.Read(part, 0, part.Length)) > 0; )
                    w.Write(mask.Next(new string(part, 0, n)));
                w.Write(mask.End());
            }
            catch (IOException) { } // whoever read this has gone
        });
    }
}
