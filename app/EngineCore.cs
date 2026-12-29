using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

// The built-in engine (a hidden llama-server): what it is started with, the file that says which model stands behind the one
// name every session asks for, and what its answers mean. Rules only, no process and no network; those are in EngineRun.cs.

// The engine that runs now. Saved, so that the next window finds it again: sessions go on while no window is open.
sealed class EngineRecord
{
    public int Pid { get; set; }
    public long Started { get; set; } // start time of the process: a number alone may belong to another program by now
    public int Port { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public string Key { get; set; }
    public string Program { get; set; }
    public string Model { get; set; } // id in the library
    public int Context { get; set; }
    public bool Settled { get; set; } // false while Model is being put in place: after a crash then, the engine may hold another
}

enum EngineState
{
    None,
    Loading,
    Loaded,
    Sleeping,
    Unloaded,
    Failed,
}

static class EngineCore
{
    // Sessions keep this name for good. A switch changes the file behind it, so no session has to start again.
    public const string ModelName = "chilli-local";

    // the prompt cache in megabytes: the engine's own 8192 is half of a small computer
    public const int CacheMb = 512;

    // long enough for a pause to think, short enough to give the memory back
    public const int SleepSeconds = 600;

    public const int MinContext = 4096,
        MaxContext = 1 << 20;
    const int KeyBytes = 32,
        MaxPathLength = 1024;

    public static string NewKey()
    {
        return Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(KeyBytes)).ToLowerInvariant();
    }

    public static bool KeyOk(string key)
    {
        return key != null && key.Length == KeyBytes * 2 && key.All(Uri.IsHexDigit);
    }

    // The path stands in a settings file with one setting per line: a line break or a comment sign could add or cut one
    public static bool PathOk(string path)
    {
        return !string.IsNullOrEmpty(path)
            && path.Length <= MaxPathLength
            && path == path.Trim()
            && path.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase)
            && !path.Any(c => char.IsControl(c) || c == ';' || c == '#' || c == '\u2028' || c == '\u2029')
            && !HasHalfPair(path)
            && SafePath.IsLocalDrivePath(path);
    }

    // half of a surrogate pair cannot be written as UTF-8: the engine would look for another file
    static bool HasHalfPair(string text)
    {
        for (int i = 0; i < text.Length; i++)
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                i++;
            else if (char.IsSurrogate(text[i]))
                return true;
        return false;
    }

    // The settings file of the engine with exactly one model
    public static string Preset(string path, int context)
    {
        if (!PathOk(path))
            throw new ArgumentException("not a path for the engine");
        if (context < MinContext || context > MaxContext)
            throw new ArgumentOutOfRangeException(nameof(context));
        return "version = 1\n\n["
            + ModelName
            + "]\nmodel = "
            + path
            + "\nctx-size = "
            + context.ToString(CultureInfo.InvariantCulture)
            + "\nparallel = 1\ncache-ram = "
            + CacheMb.ToString(CultureInfo.InvariantCulture)
            + "\n";
    }

    // No key here: a command line can be read by other programs. It goes into the environment.
    public static string[] Arguments(string presetFile, int port)
    {
        if (port < 1024 || port > 65535)
            throw new ArgumentOutOfRangeException(nameof(port));
        return new[]
        {
            "--models-preset",
            presetFile,
            "--models-max",
            "1",
            "--sleep-idle-seconds",
            SleepSeconds.ToString(CultureInfo.InvariantCulture),
            "--offline",
            "--log-disable", // its log would hold text of the sessions
            "--cors-origins",
            "localhost", // no web page may ask it
            "--host",
            "127.0.0.1",
            "--port",
            port.ToString(CultureInfo.InvariantCulture),
        };
    }

    // Settings of the user for another llama.cpp must not change this one: its variables all start with one of these
    public static bool Inherited(string variable)
    {
        return !variable.StartsWith("LLAMA_", StringComparison.OrdinalIgnoreCase)
            && !variable.StartsWith("GGML_", StringComparison.OrdinalIgnoreCase)
            && !variable.StartsWith("HF_", StringComparison.OrdinalIgnoreCase)
            && !variable.Equals("MODEL_ENDPOINT", StringComparison.OrdinalIgnoreCase);
    }

    // Every session knows the key, and with it the engine would also download models and delete those in its cache. So its
    // cache is an empty folder of Chilli, and the address it downloads from leads nowhere.
    public static Dictionary<string, string> Variables(string key, string emptyCache)
    {
        return new Dictionary<string, string>
        {
            ["LLAMA_API_KEY"] = key,
            ["LLAMA_CACHE"] = emptyCache,
            ["HF_HUB_CACHE"] = emptyCache,
            ["MODEL_ENDPOINT"] = "http://127.0.0.1:9/",
        };
    }

    // The answer to /models. None = not the engine of Chilli, or an answer that says nothing
    public static EngineState State(string json, out int context)
    {
        context = 0;
        try
        {
            using var d = JsonDocument.Parse(json ?? "");
            if (d.RootElement.ValueKind != JsonValueKind.Object || !d.RootElement.TryGetProperty("data", out var data))
                return EngineState.None;
            if (data.ValueKind != JsonValueKind.Array)
                return EngineState.None;
            foreach (var m in data.EnumerateArray())
            {
                if (m.ValueKind != JsonValueKind.Object || Text(m, "id") != ModelName)
                    continue;
                if (
                    m.TryGetProperty("context_length", out var c)
                    && c.ValueKind == JsonValueKind.Number
                    && c.TryGetInt32(out int n)
                    && n > 0
                )
                    context = n;
                if (!m.TryGetProperty("status", out var status) || status.ValueKind != JsonValueKind.Object)
                    return EngineState.None;
                if (status.TryGetProperty("failed", out var failed) && failed.ValueKind == JsonValueKind.True)
                    return EngineState.Failed;
                switch (Text(status, "value"))
                {
                    case "loaded":
                        return EngineState.Loaded;
                    case "loading":
                        return EngineState.Loading;
                    case "sleeping":
                        return EngineState.Sleeping;
                    case "unloaded":
                        return EngineState.Unloaded;
                    default:
                        return EngineState.None;
                }
            }
        }
        catch (Exception e) when (e is JsonException || e is InvalidOperationException)
        {
            // half an answer, or text that is no text: the same as no answer
        }
        return EngineState.None;
    }

    // An engine that nobody used for a while holds memory for nothing. Its model sleeps by then; one that is awake was just asked
    public static bool MayStop(EngineState state, bool inUse, bool answering)
    {
        return !inUse && !answering && (state == EngineState.Sleeping || state == EngineState.Unloaded);
    }

    // The answer to /slots. Anything unclear counts as working: a switch then waits instead of cutting an answer off
    public static bool Working(string json)
    {
        try
        {
            using var d = JsonDocument.Parse(json ?? "");
            return d.RootElement.ValueKind != JsonValueKind.Array
                || d.RootElement.EnumerateArray()
                    .Any(s =>
                        s.ValueKind != JsonValueKind.Object
                        || !s.TryGetProperty("is_processing", out var p)
                        || p.ValueKind != JsonValueKind.False
                    );
        }
        catch (JsonException)
        {
            return true;
        }
    }

    static string Text(JsonElement o, string name)
    {
        return o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
    }

    // ---------------- the saved record; the key is not in it but in a file of its own ----------------
    public static string Write(EngineRecord record)
    {
        return JsonSerializer.Serialize(record);
    }

    // null = nothing usable: a new engine is started then
    public static EngineRecord Read(string text, string key)
    {
        try
        {
            var r = string.IsNullOrWhiteSpace(text) ? null : JsonSerializer.Deserialize<EngineRecord>(text);
            if (r == null || r.Pid <= 1 || r.Port < 1024 || r.Port > 65535 || string.IsNullOrEmpty(r.Program) || !KeyOk(key?.Trim()))
                return null;
            r.Key = key.Trim();
            return r;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
