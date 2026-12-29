using System;
using System.IO;
using System.Text.Json;

// Runs all C# tests and counts them. Special runs: "gitstatus <folder>", "machines <distro>" and Chilli's own question helper for ssh.
static class Tests
{
    static int n,
        fail;
#if MAC
    // "start of the test's name | why it says nothing on a Mac"
    static int skipped;
    static readonly System.Collections.Generic.HashSet<string> used = new System.Collections.Generic.HashSet<string>();
    static readonly System.Collections.Generic.Dictionary<string, string> Skip = LoadSkip();

    static System.Collections.Generic.Dictionary<string, string> LoadSkip()
    {
        var d = new System.Collections.Generic.Dictionary<string, string>();
        string dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "mac-skip.txt")))
            dir = Path.GetDirectoryName(dir);
        if (dir == null)
            return d;
        foreach (var l in File.ReadAllLines(Path.Combine(dir, "mac-skip.txt")))
        {
            int i = l.LastIndexOf(" | ");
            if (i > 0 && l[0] != '#')
                d[l.Substring(0, i)] = l.Substring(i + 3);
        }
        return d;
    }
#endif

    static void T(string name, Func<bool> f)
    {
#if MAC
        string why = null;
        foreach (var k in Skip)
            if (name.StartsWith(k.Key, StringComparison.Ordinal))
            {
                why = k.Value;
                used.Add(k.Key);
            }
        if (why != null)
        {
            skipped++;
            return;
        }
#endif
        n++;
        bool ok;
        try
        {
            ok = f();
        }
        catch (Exception e)
        {
            ok = false;
            name += " threw " + e.Message;
        }
        if (!ok)
        {
            fail++;
            Console.WriteLine("FAIL " + name);
        }
    }

    // a group that breaks off counts as one failure and the next group still runs
    static void G(string name, Action a)
    {
        try
        {
            a();
        }
        catch (Exception e)
        {
            n++;
            fail++;
            Console.WriteLine(
                "FAIL group " + name + " stopped: " + e.GetType().Name + " " + e.Message + (e.StackTrace ?? "").Split('\n')[0]
            );
        }
    }

    static int Main(string[] args)
    {
        if (MachineAsk.Wanted(args))
            return MachineAsk.Run(args[0]); // This program plays Chilli.exe for ssh
        if (args.Length == 2 && args[0] == "machines")
            return MachineLiveTests.Run(args[1]); // Against the throwaway server (scripts\test-machines-server.sh)
        // "gitstatus <folder>" runs the real app\GitSafe.Status once (used by tests\test-git-hardening.ps1)
        if (args.Length == 2 && args[0] == "gitstatus")
        {
            string o = GitSafe.Status(args[1], _ => true, out _, out _);
            Console.Write((o ?? "<null>").Replace('\0', '\n'));
            return o == null ? 3 : 0;
        }
        string dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "cwd-cases.json")))
            dir = Path.GetDirectoryName(dir);
        if (dir == null)
        {
            Console.WriteLine("cwd-cases.json not found");
            return 2;
        }

        // 1. path guard: same cases as the JS rule (tests/test-safe.js)
        using (
            var d = JsonDocument.Parse(
                File.ReadAllText(Path.Combine(dir, OperatingSystem.IsMacOS() ? "cwd-cases-mac.json" : "cwd-cases.json"))
            )
        )
            foreach (var c in d.RootElement.EnumerateArray())
            {
                string p = c.GetProperty("p").GetString();
                bool want = c.GetProperty("ok").GetBoolean();
                T(
                    "IsLocalDrivePath " + JsonSerializer.Serialize(p.Length > 60 ? p.Substring(0, 60) : p),
                    () => SafePath.IsLocalDrivePath(p) == want
                );
            }
        T("IsLocalDrivePath null", () => !SafePath.IsLocalDrivePath(null));
        T("Clean strips bidi/zero-width/tag chars", () => TextClean.Clean("ab‮cd​ef⁦g﻿󠁁h", 256) == "abcdefgh");
        T("Clean control chars become spaces", () => TextClean.Clean("a\u001b[31mb\u0007", 256) == "a [31mb ");
        T("Clean caps length", () => TextClean.Clean(new string('x', 100000), 300).Length == 300);
        T("Clean keeps normal text", () => TextClean.Clean("Café ✳ 日本", 256) == "Café ✳ 日本");

        G("state files", RunStateFileTests);
        G("FileTests", () => FileTests.Run(dir, T));
        G("HostTests", () => HostTests.Run(T));
        G("SessionHostTests", () => SessionHostTests.Run(T));
        G("TranscriptTests", () => TranscriptTests.Run(T));
        G("UpdateTests", () => UpdateTests.Run(T));
        G("UpdateAheadTests", () => UpdateAheadTests.Run(T));
        G("StartTests", () => StartTests.Run(T));
        G("PaneTests", () => PaneTests.Run(T));
        G("GitHistoryTests", () => GitHistoryTests.Run(T));
        G("GitTests", () => GitTests.Run(T));
        G("MachineTests", () => MachineTests.Run(T));
        G("AgentAccessTests", () => AgentAccessTests.Run(T));
        G("ActivityTests", () => ActivityTests.Run(T));
        G("ClaudeArgsTests", () => ClaudeArgsTests.Run(T));
        G("TerminalTextTests", () => TerminalTextTests.Run(T));
        G("PipeTrustTests", () => PipeTrustTests.Run(T));
        G("WorkspaceTests", () => WorkspaceTests.Run(T));
        G("PhonePairingTests", () => PhonePairingTests.Run(T));
        G("PhoneLinkTests", () => PhoneLinkTests.Run(T));
        G("LocalModelTests", () => LocalModelTests.Run(T));
        G("EngineTests", () => EngineTests.Run(T));
        G("GgufTests", () => GgufTests.Run(T));
        G("ModelFitTests", () => ModelFitTests.Run(T));
        G("ChatTests", () => ChatTests.Run(T));
        G("NoteTests", () => NoteTests.Run(T));
        G("VaultTests", () => VaultTests.Run(T));
        G("ChatServiceTests", () => ChatServiceTests.Run(T));
        G("ChatPageTests", () => ChatPageTests.Run(T));
        G("DocTextTests", () => DocTextTests.Run(T));
        G("ModelHubTests", () => ModelHubTests.Run(T));
        G("ModelDownloadTests", () => ModelDownloadTests.Run(T));
        G("ModelLibraryTests", () => ModelLibraryTests.Run(T));
        G("ModelFinderTests", () => ModelFinderTests.Run(T));
        G("PhoneServerTests", () => PhoneServerTests.Run(T));
        G("PhoneShellTests", () => PhoneShellTests.Run(T));
        G("PhoneLocalTests", () => PhoneServerTests.RunLocal(T));
        G("PreviewTests", () => PreviewTests.Run(dir, T));
        G("CookieTests", () => CookieTests.Run(dir, T));
        G("FirstMessageTests", () => FirstMessageTests.Run(T));
        G("AccountTests", () => AccountTests.Run(T));
        G("LauncherOptionsTests", () => LauncherOptionsTests.Run(T));
        G("LaunchArgsTests", () => LaunchArgsTests.Run(T));
        G("ExternalUrlTests", () => ExternalUrlTests.Run(T));
        G("StyleFileTests", () => StyleFileTests.Run(T));
        G("PreviewAgentTests", () => PreviewAgentTests.Run(T));
        G("PreviewHistoryTests", () => PreviewHistoryTests.Run(dir, T));
        G("PreviewPickTests", () => PreviewPickTests.Run(dir, T));
        G("PreviewInputTests", () => PreviewInputTests.Run(dir, T));
        G("PreviewFullTests", () => PreviewFullTests.Run(T));
        G("PreviewRulesTests", () => PreviewRulesTests.Run(dir, T));
        G("KeyAndLogTests", () => KeyAndLogTests.Run(T));
        G("UiAgentTests", () => UiAgentTests.Run(T));
        G("UiDriveTests", () => UiDriveTests.Run(T));
        G("GitProjectsTests", () => GitProjectsTests.Run(T));
        G("UiSuggestTests", () => UiSuggestTests.Run(T));
        G("WatcherTests", () => WatcherTests.Run(T));
        G("WatcherRunTests", () => WatcherRunTests.Run(T));
        G("WatchPolicyTests", () => WatchPolicyTests.Run(T));
        G("WatchRecordTests", () => WatchRecordTests.Run(T));
        G("RunFilesTests", () => RunFilesTests.Run(T));
        G("QueueTests", () => QueueTests.Run(T));
        G("ScheduleTests", () => ScheduleTests.Run(T));
        G("CodexUsageTests", () => CodexUsageTests.Run(T));
        G("UiCliTests", () => UiCliTests.Run(dir, T));
        G("SystemTests", () => SystemTests.Run(T));
        G("GitSafeTests", () => GitSafeTests.Run(T));
        G("PromptTests", () => PromptTests.Run(T));
#if MAC
        G("MacTests", () => MacTests.Run(T));
        G("MacUpdateTests", () => MacUpdateTests.Run(T));
#endif
#if MAC
        foreach (var k in Skip.Keys)
            if (!used.Contains(k))
            {
                Console.WriteLine("FAIL mac-skip.txt names a test that does not exist: " + k);
                fail++;
                n++;
            }
        Console.WriteLine(skipped + " tests of Windows itself left out (tests/cs/mac-skip.txt)");
#endif
        Console.WriteLine((n - fail) + "/" + n + " passed");
        return fail == 0 ? 0 : 1;
    }

    // How version 1.0.0 did it, to compare with
    static string OldSavedTabsJson(string p)
    {
        try
        {
            return File.Exists(p) ? File.ReadAllText(p) : "[]";
        }
        catch
        {
            return "[]";
        }
    }

    static bool PageCanParse(string saved)
    {
        try
        {
            using (JsonDocument.Parse("{\"t\":\"sessions\",\"list\":[],\"saved\":" + saved + "}"))
                return true;
        }
        catch
        {
            return false;
        }
    }

    static void RunStateFileTests()
    {
        string dir = Path.Combine(Path.GetTempPath(), "chilli-safefile-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string tabs = Path.Combine(dir, "tabs.json");
            string v1 = "[{\"id\":1,\"kind\":\"shell\",\"cwd\":\"C:\\\\work\",\"name\":\"\"}]";
            string v2 =
                "[{\"id\":1,\"kind\":\"shell\",\"cwd\":\"C:\\\\work\",\"name\":\"\"},{\"id\":2,\"kind\":\"claude\",\"cwd\":\"C:\\\\x\",\"name\":\"\",\"sid\":\"0b6c3a2e-0000-4000-8000-000000000000\"}]";
            SafeFile.WriteAtomic(tabs, v1);
            T(
                "first write creates the file, no .bak yet",
                () => File.ReadAllText(tabs) == v1 && !File.Exists(tabs + ".bak") && !File.Exists(tabs + ".tmp")
            );
            SafeFile.WriteAtomic(tabs, v2);
            T(
                "second write keeps the previous version as .bak",
                () => File.ReadAllText(tabs) == v2 && File.ReadAllText(tabs + ".bak") == v1
            );
            T("written without BOM (1.0.0 format)", () => File.ReadAllBytes(tabs)[0] == (byte)'[');
            T(
                "1.0.0 reader still reads it",
                () =>
                {
                    using (var d = JsonDocument.Parse(File.ReadAllText(tabs)))
                        return d.RootElement.GetArrayLength() == 2;
                }
            );

            // crash mid-write in 1.0.0 = truncated file
            File.WriteAllText(tabs, v2.Substring(0, 30));
            string oldOut = OldSavedTabsJson(tabs),
                newOut = SafeFile.ReadValid(tabs, SafeFile.IsJsonArray) ?? "[]";
            Console.WriteLine(
                "  corrupt tabs.json before (1.0.0): saved=" + oldOut + "  -> page can parse sessions message: " + PageCanParse(oldOut)
            );
            Console.WriteLine("  corrupt tabs.json AFTER: saved=" + newOut + "  -> page can parse: " + PageCanParse(newOut));
            T("before: corrupt tabs.json breaks the sessions message", () => !PageCanParse(oldOut));
            T("after: corrupt tabs.json falls back to .bak", () => newOut == v1 && PageCanParse(newOut));

            File.WriteAllText(tabs, "");
            T("empty file falls back to .bak", () => SafeFile.ReadValid(tabs, SafeFile.IsJsonArray) == v1);
            File.WriteAllText(tabs, "[]");
            T(
                "a valid empty list is used, not the .bak (closed tabs stay closed)",
                () => SafeFile.ReadValid(tabs, SafeFile.IsJsonArray) == "[]"
            );
            File.WriteAllText(tabs, v1, new System.Text.UTF8Encoding(true));
            T("file saved with a BOM is read", () => SafeFile.ReadValid(tabs, SafeFile.IsJsonArray) == v1);
            File.WriteAllText(tabs, "{}");
            T("wrong JSON kind falls back", () => SafeFile.ReadValid(tabs, SafeFile.IsJsonArray) == v1);

            string big = Path.Combine(dir, "big.json");
            File.WriteAllText(big, "[" + new string(' ', 1100000) + "]");
            T("file over 1 MB is not read", () => SafeFile.ReadValid(big, SafeFile.IsJsonArray) == null);
            T(
                "missing file and no .bak gives null",
                () => SafeFile.ReadValid(Path.Combine(dir, "none.json"), SafeFile.IsJsonArray) == null
            );

            string cfg = Path.Combine(dir, "config.json");
            File.WriteAllText(cfg, "{ \"theme\": \"chilli\" }");
            SafeFile.KeepLastGood(cfg, File.ReadAllText(cfg));
            T("config: last good copy kept as .bak", () => File.ReadAllText(cfg + ".bak") == "{ \"theme\": \"chilli\" }");
            File.WriteAllText(cfg, "{ \"theme\": ");
            T("config: broken edit is not copied over the .bak", () => File.ReadAllText(cfg + ".bak") == "{ \"theme\": \"chilli\" }");
        }
        finally
        {
            try
            {
                Directory.Delete(dir, true);
            }
            catch { }
        }
    }
}
