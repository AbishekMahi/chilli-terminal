using System;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

// The built-in engine: app/EngineCore.cs, app/EngineFiles.cs, and that app/EngineRun.cs never ends a process of somebody else
static class EngineTests
{
    static bool Throws<E>(Action a)
        where E : Exception
    {
        try
        {
            a();
            return false;
        }
        catch (E)
        {
            return true;
        }
    }

    static MemoryStream Tar(params (string name, TarEntryType type, string link)[] entries)
    {
        var all = new MemoryStream();
        using (var gz = new GZipStream(all, CompressionLevel.Fastest, true))
        using (var tar = new TarWriter(gz, TarEntryFormat.Pax, true))
            foreach (var (name, type, link) in entries)
            {
                var e = new PaxTarEntry(type, name);
                if (link != null)
                    e.LinkName = link;
                else if (type == TarEntryType.RegularFile)
                    e.DataStream = new MemoryStream(Encoding.ASCII.GetBytes("x"));
                tar.WriteEntry(e);
            }
        all.Position = 0;
        return all;
    }

    static T InTemp<T>(Func<string, T> use)
    {
        string dir = Directory.CreateTempSubdirectory("chilli-engine-").FullName;
        try
        {
            return use(dir);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    static string Models(string status, string id = "chilli-local")
    {
        return "{\"data\":[{\"id\":\"" + id + "\",\"context_length\":65536,\"status\":" + status + "}]}";
    }

    public static void Run(Action<string, Func<bool>> T)
    {
        string root = Os.Mac ? "/Users/me/" : "C:\\Users\\me\\",
            good = root + "my models (1)" + Path.DirectorySeparatorChar + "a=b.gguf";
        T("engine: a usual path is fine", () => EngineCore.PathOk(good) && EngineCore.PathOk(root + "O'Brien.gguf"));
        T(
            "engine: cannot download, and does not see the user's own models",
            () =>
            {
                var v = EngineCore.Variables("k", "/empty");
                return v["LLAMA_CACHE"] == "/empty"
                    && v["HF_HUB_CACHE"] == "/empty"
                    && v["MODEL_ENDPOINT"].StartsWith("http://127.0.0.1:")
                    && !EngineCore.Inherited("HF_HUB_CACHE")
                    && !EngineCore.Inherited("HF_ENDPOINT")
                    && !EngineCore.Inherited("MODEL_ENDPOINT");
            }
        );
        foreach (string bad in new[] { "x\nport = 1.gguf", "x\r.gguf", "x;y.gguf", "x#y.gguf", "x\u2028y.gguf", "x.txt", "x.gguf " })
            T(
                "engine: refuses the path " + JsonName(bad),
                () => !EngineCore.PathOk(root + bad) && Throws<ArgumentException>(() => EngineCore.Preset(root + bad, 32768))
            );
        T(
            "engine: refuses no path and a path of the network",
            () =>
                !EngineCore.PathOk(null)
                && !EngineCore.PathOk("")
                && !EngineCore.PathOk(@"\\server\x\a.gguf")
                && !EngineCore.PathOk("a.gguf")
        );
        T(
            "engine: the settings have one model and one setting per line",
            () =>
            {
                var lines = EngineCore.Preset(good, 49152).Split('\n');
                return lines.Count(l => l.StartsWith('[')) == 1
                    && lines.Count(l => l.StartsWith("model = ")) == 1
                    && lines.Contains("[chilli-local]")
                    && lines.Contains("ctx-size = 49152")
                    && lines.Contains("model = " + good);
            }
        );
        T(
            "engine: refuses a senseless context",
            () =>
                Throws<ArgumentOutOfRangeException>(() => EngineCore.Preset(good, 0))
                && Throws<ArgumentOutOfRangeException>(() => EngineCore.Preset(good, int.MaxValue))
        );
        T(
            "engine: listens on this computer only and has no key on its command line",
            () =>
            {
                var a = EngineCore.Arguments("p.ini", 50000).ToList();
                return a[a.IndexOf("--host") + 1] == "127.0.0.1"
                    && a[a.IndexOf("--models-max") + 1] == "1"
                    && !a.Any(x => x.Contains("key"))
                    && a.Contains("--log-disable");
            }
        );
        T("engine: refuses a system port", () => Throws<ArgumentOutOfRangeException>(() => EngineCore.Arguments("p", 80)));
        T(
            "engine: settings for another llama.cpp do not reach it",
            () =>
                !EngineCore.Inherited("LLAMA_ARG_HOST")
                && !EngineCore.Inherited("llama_api_key")
                && !EngineCore.Inherited("HF_TOKEN")
                && EngineCore.Inherited("PATH")
        );
        T(
            "engine: keys are new and long",
            () =>
                EngineCore.NewKey() != EngineCore.NewKey()
                && EngineCore.KeyOk(EngineCore.NewKey())
                && !EngineCore.KeyOk("abc")
                && !EngineCore.KeyOk(null)
                && !EngineCore.KeyOk(new string('$', 64))
        );

        T(
            "engine: loaded, with its context",
            () => EngineCore.State(Models("{\"value\":\"loaded\"}"), out int c) == EngineState.Loaded && c == 65536
        );
        T(
            "engine: only an unused one that sleeps is stopped",
            () =>
                EngineCore.MayStop(EngineState.Sleeping, false, false)
                && EngineCore.MayStop(EngineState.Unloaded, false, false)
                && !EngineCore.MayStop(EngineState.Loaded, false, false)
                && !EngineCore.MayStop(EngineState.None, false, false)
                && !EngineCore.MayStop(EngineState.Sleeping, true, false)
                && !EngineCore.MayStop(EngineState.Sleeping, false, true)
        );
        T(
            "engine: failed wins over unloaded",
            () => EngineCore.State(Models("{\"value\":\"unloaded\",\"failed\":true}"), out _) == EngineState.Failed
        );
        T(
            "engine: another program is not the engine",
            () => EngineCore.State(Models("{\"value\":\"loaded\"}", "other"), out _) == EngineState.None
        );
        foreach (
            string odd in new[]
            {
                null,
                "",
                "[]",
                "{",
                "{\"data\":1}",
                "{\"data\":[1,null]}",
                "{\"data\":[{\"id\":\"chilli-local\"}]}",
                "{\"data\":[{\"id\":\"\\ud800\"}]}",
                Models("{\"value\":\"new\"}"),
            }
        )
            T("engine: says nothing for " + JsonName(odd), () => EngineCore.State(odd, out _) == EngineState.None);

        T(
            "engine: idle only when every slot says so",
            () => !EngineCore.Working("[{\"is_processing\":false}]") && !EngineCore.Working("[]")
        );
        foreach (
            string odd in new[]
            {
                null,
                "{}",
                "[",
                "[1]",
                "[{}]",
                "[{\"is_processing\":true}]",
                "[{\"is_processing\":false},{\"is_processing\":true}]",
            }
        )
            T("engine: working or unclear, so a switch waits: " + JsonName(odd), () => EngineCore.Working(odd));
        T(
            "engine: refuses half of a surrogate pair in a path",
            () => !EngineCore.PathOk(root + "\ud800.gguf") && EngineCore.PathOk(root + "\U0001F336.gguf")
        );

        string key = EngineCore.NewKey();
        var record = new EngineRecord
        {
            Pid = 4242,
            Started = 5,
            Port = 50000,
            Key = key,
            Program = "/x/llama-server",
            Model = "m",
            Context = 32768,
        };
        T(
            "engine: the record has no key in it and comes back",
            () =>
                !EngineCore.Write(record).Contains(key)
                && EngineCore.Read(EngineCore.Write(record), key + "\n") is EngineRecord r
                && r.Key == key
                && r.Port == 50000
                && r.Model == "m"
        );
        T(
            "engine: a record from the middle of a switch says so",
            () =>
                !EngineCore.Read(EngineCore.Write(record), key).Settled
                && EngineCore
                    .Read(
                        EngineCore.Write(
                            new EngineRecord
                            {
                                Pid = 4242,
                                Port = 50000,
                                Program = "/x",
                                Settled = true,
                            }
                        ),
                        key
                    )
                    .Settled
        );
        T(
            "engine: no record without its key, or from a broken file",
            () =>
                EngineCore.Read(EngineCore.Write(record), null) == null
                && EngineCore.Read("{", key) == null
                && EngineCore.Read(null, key) == null
                && EngineCore.Read("{\"Pid\":1,\"Port\":50000,\"Program\":\"x\"}", key) == null
        );
        T(
            "engine: never ends a process that is not its own",
            () =>
            {
                using var me = System.Diagnostics.Process.GetCurrentProcess();
                var other = new EngineRecord
                {
                    Pid = me.Id,
                    Started = 5,
                    Port = 50000,
                    Key = key,
                    Program = me.MainModule.FileName,
                };
                EngineRun.Stop(other); // right number, wrong start time
                other.Started = new DateTimeOffset(me.StartTime).ToUnixTimeMilliseconds();
                other.Program = "/x/llama-server";
                EngineRun.Stop(other); // right number and time, wrong program
                return !EngineRun.Alive(other) && !EngineRun.Alive(null);
            }
        );

        T(
            "engine: files for the computers it supports",
            () =>
                EngineFiles.For(true, Architecture.Arm64) != null
                && EngineFiles.For(false, Architecture.X64) != null
                && EngineFiles.For(false, Architecture.Arm64) != null
                && EngineFiles.For(true, Architecture.X64) == null
                && EngineFiles.For(false, Architecture.X86) == null
        );
        T(
            "engine: takes the server, its libraries and the licence only",
            () =>
                EngineFiles.Plain("llama-b1/llama-server") == "llama-server"
                && EngineFiles.Plain("ggml-vulkan.dll") == "ggml-vulkan.dll"
                && EngineFiles.Plain("a/LICENSE") == "LICENSE"
                && EngineFiles.Plain("a/llama-cli") == null
                && EngineFiles.Plain("a/") == null
                && EngineFiles.Plain("..") == null
                && EngineFiles.Plain("x.dll\n") == null
        );
        T(
            "engine: a name with folders lands beside the others",
            () =>
                InTemp(dir =>
                {
                    EngineFiles.Untar(
                        Tar(("../../llama-server", TarEntryType.RegularFile, null), ("a/llama-cli", TarEntryType.RegularFile, null)),
                        dir
                    );
                    return Directory.GetFileSystemEntries(dir).Length == 1 && File.Exists(Path.Combine(dir, "llama-server"));
                })
        );
        foreach (string to in new[] { "/etc/passwd", "../x.dylib", "a/libx.dylib", "llama-cli" })
            T(
                "engine: refuses a link to " + to,
                () =>
                    InTemp(dir =>
                        Throws<InvalidDataException>(() => EngineFiles.Untar(Tar(("liba.dylib", TarEntryType.SymbolicLink, to)), dir))
                    )
            );
        T(
            "engine: refuses the same file twice",
            () =>
                InTemp(dir =>
                    Throws<IOException>(() =>
                        EngineFiles.Untar(
                            Tar(("a/liba.dylib", TarEntryType.RegularFile, null), ("b/liba.dylib", TarEntryType.RegularFile, null)),
                            dir
                        )
                    )
                )
        );
        T(
            "engine: refuses a hard link",
            () =>
                InTemp(dir =>
                    Throws<InvalidDataException>(() => EngineFiles.Untar(Tar(("liba.dylib", TarEntryType.HardLink, "libb.dylib")), dir))
                )
        );
        T("engine: nothing is installed in an empty folder", () => InTemp(dir => EngineFiles.Installed(dir) == null));
    }

    static string JsonName(string s)
    {
        return System.Text.Json.JsonSerializer.Serialize(s);
    }
}
