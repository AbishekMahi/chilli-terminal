using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

// The chat view and the context meter: which record of Claude Code belongs to a tab, and what the page gets from it.
// Reading the records themselves: Transcript.cs.
partial class MainForm
{
    const int MaxTitleSearch = 25;

    // the title each tab has, and the record that was found by it; each under its own lock
    readonly Dictionary<int, string> ttl = new Dictionary<int, string>(),
        resolved = new Dictionary<int, string>();

    static string StatusDir
    {
        get { return Path.Combine(Profile.LocalDir, "status"); }
    }

    // Claude Code names the folder of a project after its path
    // in the account folder of this tab when it has one
    string ProjectDir(int id, string cwd)
    {
        return Path.Combine(ProjectsOf(id), Regex.Replace(cwd ?? "", "[^A-Za-z0-9]", "-"));
    }

    static string TitleOf(FileInfo file)
    {
        return Transcript.Title(file.FullName);
    }

    void SetTitle(int id, string title)
    {
        lock (ttl)
            ttl[id] = title;
    }

    void ForgetTranscript(int id)
    {
        ForgetTabAgent(id);
        lock (ttl)
            ttl.Remove(id);
        lock (resolved)
            resolved.Remove(id);
    }

    // The record of a tab: by the id of its Claude session if that is known, else by the title of the tab (several sessions can
    // share a folder), else the newest one.
    FileInfo FindTranscript(int id, string dir)
    {
        string sid = SidOf(id);
        if (sid != null)
        {
            var own = new FileInfo(Path.Combine(dir, sid + ".jsonl"));
            if (own.Exists)
                return own;
        }
        string title,
            known;
        lock (ttl)
            ttl.TryGetValue(id, out title);
        lock (resolved)
            resolved.TryGetValue(id, out known);
        if (known != null && File.Exists(known))
        {
            var last = new FileInfo(known);
            if (string.IsNullOrEmpty(title) || TitleOf(last).Equals(title, StringComparison.OrdinalIgnoreCase))
                return last;
        }
        FileInfo best = null;
        try
        {
            var all = new DirectoryInfo(dir).GetFiles("*.jsonl").OrderByDescending(f => f.LastWriteTimeUtc).ToList();
            if (!string.IsNullOrEmpty(title))
                best = all.Take(MaxTitleSearch).FirstOrDefault(f => SameTitle(TitleOf(f), title));
            best ??= all.FirstOrDefault();
        }
        catch { } // the folder is gone
        if (best != null)
            lock (resolved)
                resolved[id] = best.FullName;
        return best;
    }

    // one of them may be cut short
    static bool SameTitle(string a, string b)
    {
        return a.Length > 0 && (a.StartsWith(b, StringComparison.OrdinalIgnoreCase) || b.StartsWith(a, StringComparison.OrdinalIgnoreCase));
    }

    // file and offset = what the page has already
    void ReadChat(int id, string cwd, string file, long offset)
    {
        List<Transcript.Message> events = null;
        bool reset = false;
        try
        {
            string dir = ProjectDir(id, cwd);
            if (!SafePath.IsLocalDrivePath(file))
                file = "";
            var record = Directory.Exists(dir) ? ChatRecord(id, dir, file) : null;
            if (record == null)
            {
                file = "";
                offset = 0;
                reset = true;
            }
            else
            {
                if (file != record.FullName)
                    offset = 0;
                file = record.FullName;
                bool whole = offset <= 0;
                events = Transcript.Chat(file, ref offset, (b64, path) => b64 != null ? ImgFromBase64(b64) : ImgFromFile(path));
                reset = whole && events != null;
            }
        }
        catch
        {
            events = null; // the page asks again, from the same place
            reset = false;
        }
        PostLater(
            new
            {
                t = "chat",
                id,
                file,
                offset,
                reset,
                events = events ?? new List<Transcript.Message>(),
            }
        );
    }

    FileInfo ChatRecord(int id, string dir, string file)
    {
        if (file.Length == 0 || !File.Exists(file))
            return FindTranscript(id, dir);
        // without an exact id a newer record may have started in the same folder
        return (SidOf(id) == null ? FindTranscript(id, dir) : null) ?? new FileInfo(file);
    }

    // The context meter: the status line of Claude Code wrote exact numbers, else they are read from the record of this very
    // session. Not known = no meter; the record of another session would show a wrong number.
    void ReadUsage(int id, string cwd)
    {
        object answer = new
        {
            t = "usage",
            id,
            ok = false,
        };
        try
        {
            string sid = SidOf(id);
            if (sid != null)
                answer = StatusUsage(id, sid) ?? RecordUsage(id, sid, ProjectDir(id, cwd)) ?? answer;
        }
        catch { }
        PostLater(answer);
    }

    static object StatusUsage(int id, string sid)
    {
        string file = Path.Combine(StatusDir, sid + ".json");
        if (!File.Exists(file))
            return null;
        return new
        {
            t = "usage",
            id,
            ok = true,
            exact = true,
            status = File.ReadAllText(file),
            updated = File.GetLastWriteTime(file).ToString("HH:mm:ss"),
        };
    }

    static object RecordUsage(int id, string sid, string dir)
    {
        var record = new FileInfo(Path.Combine(dir, sid + ".jsonl"));
        var use = record.Exists ? Transcript.LastUse(record.FullName) : null;
        if (use == null)
            return null;
        return new
        {
            t = "usage",
            id,
            ok = true,
            model = use.Model,
            input = use.Input,
            cacheRead = use.CacheRead,
            cacheWrite = use.CacheWrite,
            output = use.Output,
            session = sid,
            updated = record.LastWriteTime.ToString("HH:mm:ss"),
        };
    }
}
