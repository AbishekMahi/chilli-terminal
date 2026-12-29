using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

// The activity view, window side. The page asks {t:"activity"} about once a second while the panel is open and in
// front, and gets only the new lines of the record (Activity.cs). With agent it asks for the record of a sub-agent,
// with bg for the end of a background command's output, with live for the output of a running command.
partial class MainForm
{
    // A test profile may use another folder with records, so a test never writes into the real one.
    static string ProjectsRoot
    {
        get
        {
            string o = Profile.Name.Length > 0 ? Profile.Env("CHILLI_CLAUDE_PROJECTS") : null;
            return !string.IsNullOrEmpty(o) && SafePath.IsLocalDrivePath(o)
                ? o
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "projects");
        }
    }

    const int MaxSkip = 500,
        MaxLiveText = 256 * 1024,
        MaxBgText = 64 * 1024;

    void OnActivity(JsonElement r)
    {
        string S(string key)
        {
            return r.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
        }
        long L(string key)
        {
            return r.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long x) ? x : 0;
        }
        int id = r.TryGetProperty("id", out var iv) && iv.ValueKind == JsonValueKind.Number && iv.TryGetInt32(out int ii) ? ii : 0;
        string cwd = S("cwd"),
            file = S("file"),
            agent = S("agent"),
            bg = S("bg"),
            subFile = S("subFile");
        long offset = L("offset"),
            subOffset = L("subOffset");
        string live = S("live");
        if (live.Length == 0)
            live = null;
        var skip = new HashSet<string>();
        if (r.TryGetProperty("skip", out var sk) && sk.ValueKind == JsonValueKind.Array)
            foreach (var x in sk.EnumerateArray())
                if (x.ValueKind == JsonValueKind.String && skip.Count < MaxSkip)
                    skip.Add(x.GetString());
        if (live == null)
            lock (ttl)
                ttl[id] = S("ttl");
        Task.Run(() =>
        {
            if (live != null)
                ReadLive(id, live, cwd, file, L("start"), (int)L("nth"), S("path"), L("from"), skip);
            else if (bg.Length > 0)
                ReadActivityBg(id, bg);
            else
                ReadActivity(id, cwd, file, offset, agent, subFile, subOffset);
        });
    }

    void ActivityFailed(int id, string agent, string why) =>
        PostLater(
            new
            {
                t = "activity",
                id,
                agent,
                ok = false,
                why,
            }
        );

    void ReadActivity(int id, string cwd, string file0, long offset, string agent, string subFile, long subOffset)
    {
        try
        {
            if (!SafePath.IsLocalDrivePath(cwd))
            {
                ActivityFailed(id, agent, "folder");
                return;
            }
            string dir = ProjectDir(id, cwd);
            if (!Directory.Exists(dir))
            {
                ActivityFailed(id, agent, "none");
                return;
            }
            // the page sends back a path from here; any other path, or a file that is gone, is looked up again
            if (!SafePath.IsLocalDrivePath(file0) || !InDir(file0, dir) || !File.Exists(file0))
                file0 = "";
            FileInfo fi = file0.Length > 0 ? new FileInfo(file0) : FindTranscript(id, dir);
            string sid;
            lock (sids)
                sids.TryGetValue(id, out sid);
            // maybe there is a newer session in the same folder
            if (sid == null && file0.Length > 0 && agent.Length == 0)
            {
                var nb = FindTranscript(id, dir);
                if (nb != null && nb.FullName != fi.FullName)
                    fi = nb;
            }
            if (fi == null)
            {
                ActivityFailed(id, agent, "none");
                return;
            }
            if (agent.Length > 0)
            {
                string sp = ActivityTail.SubagentPath(dir, Path.GetFileNameWithoutExtension(fi.Name), agent);
                if (sp == null || !File.Exists(sp))
                {
                    PostLater(
                        new
                        {
                            t = "activity",
                            id,
                            agent,
                            ok = false,
                            why = "none",
                            file = fi.FullName,
                        }
                    );
                    return;
                }
                var sr = ActivityTail.Read(sp, subOffset, string.Equals(subFile, sp, StringComparison.OrdinalIgnoreCase));
                PostLater(
                    new
                    {
                        t = "activity",
                        id,
                        agent,
                        ok = true,
                        file = fi.FullName,
                        subFile = sp,
                        offset = sr.Offset,
                        reset = sr.Reset,
                        size = sr.Size,
                        more = sr.More,
                        big = sr.Big,
                        text = sr.Text,
                    }
                );
                GiveBackReads(sr.Text?.Length ?? 0);
                return;
            }
            var res = ActivityTail.Read(fi.FullName, offset, string.Equals(file0, fi.FullName, StringComparison.OrdinalIgnoreCase));
            PostLater(
                new
                {
                    t = "activity",
                    id,
                    agent = "",
                    ok = true,
                    file = fi.FullName,
                    offset = res.Offset,
                    reset = res.Reset,
                    size = res.Size,
                    more = res.More,
                    big = res.Big,
                    text = res.Text,
                }
            );
            GiveBackReads(res.Text?.Length ?? 0);
        }
        catch
        {
            ActivityFailed(id, agent, "error");
        }
    }

    // Where Claude Code keeps the output of commands. On a Mac only this user can open that folder.
    static string[] OutputTemp()
    {
#if MAC
        int me = MacNative.getuid();
        return new[] { "/private/tmp/claude-" + me, "/tmp/claude-" + me, Path.GetTempPath() };
#else
        return new[] { Path.GetTempPath() };
#endif
    }

    // The output of a command while it runs: the nth file written since the command started that no other known
    // command uses. from = how much the page has; only what is new goes back.
    void ReadLive(int id, string key, string cwd, string file, long start, int nth, string path, long from, HashSet<string> skip)
    {
        void Failed(string p) =>
            PostLater(
                new
                {
                    t = "activityLive",
                    id,
                    key,
                    ok = false,
                    path = p,
                }
            );

        try
        {
            if (path.Length == 0 && SafePath.IsLocalDrivePath(cwd) && SafePath.IsLocalDrivePath(file) && InDir(file, ProjectsOf(id)))
                path =
                    ActivityTail.LiveFile(
                        OutputTemp(),
                        Path.GetFileName(Path.GetDirectoryName(file)),
                        Path.GetFileNameWithoutExtension(file),
                        start,
                        nth,
                        skip
                    ) ?? "";
            if (path.Length == 0 || !OutputTemp().Any(d => ActivityTail.IsPlainOutput(path, d)) || !File.Exists(path))
            {
                Failed(path);
                return;
            }
            string text = ActivityTail.From(path, from, MaxLiveText, out long at, out long next, out long size);
            PostLater(
                new
                {
                    t = "activityLive",
                    id,
                    key,
                    ok = true,
                    path,
                    at,
                    next,
                    size,
                    text,
                }
            );
        }
        catch
        {
            Failed("");
        }
    }

    void ReadActivityBg(int id, string path)
    {
        void Failed() =>
            PostLater(
                new
                {
                    t = "activityBg",
                    id,
                    path,
                    ok = false,
                }
            );

        try
        {
            if (!OutputTemp().Any(d => ActivityTail.IsPlainOutput(path, d)) || !File.Exists(path))
            {
                Failed();
                return;
            }
            string text = ActivityTail.Tail(path, MaxBgText, out long size);
            PostLater(
                new
                {
                    t = "activityBg",
                    id,
                    path,
                    ok = true,
                    size,
                    text,
                }
            );
        }
        catch
        {
            Failed();
        }
    }

    static bool InDir(string file, string dir)
    {
        try
        {
            string f = Path.GetFullPath(file),
                d = Path.GetFullPath(dir);
            if (!d.EndsWith(Os.Sep))
                d += Os.Sep;
            return f.StartsWith(d, Os.Names) && f.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }
}
