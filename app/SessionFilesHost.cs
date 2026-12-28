using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;

// The Files tab, window side (reader: SessionFiles.cs, page: web/feed.js).
//   {t:"sfiles", id, cwd, ttl, have}  the list, only when something is new (have = the last version)
//   {t:"sfPic", id, key}              a small picture; key = its place in the record
//   {t:"sfOpen", id, key}             the path of the file, or of a private copy when the file is gone
partial class MainForm
{
    sealed class SfState
    {
        public string File = "";
        public SessionFiles Files = new SessionFiles();
        public long Used;
    }

    const int SfPreviewSize = 420,
        SfKeepDays = 7,
        SfMaxStates = 20,
        SfMaxAgents = 100;
    readonly Dictionary<int, SfState> sfAll = new Dictionary<int, SfState>();
    static string SfDir => Path.Combine(Profile.LocalDir, "session-pictures");

    // What was read for a session. The one not used for longest is dropped, and read again when it is needed.
    SfState SfOf(int id)
    {
        lock (sfAll)
        {
            if (!sfAll.TryGetValue(id, out var st))
            {
                if (sfAll.Count >= SfMaxStates)
                    sfAll.Remove(sfAll.OrderBy(x => x.Value.Used).First().Key);
                sfAll[id] = st = new SfState();
            }
            st.Used = Environment.TickCount64;
            return st;
        }
    }

    void OnSessionFiles(JsonElement r)
    {
        int id = r.TryGetProperty("id", out var iv) && iv.ValueKind == JsonValueKind.Number && iv.TryGetInt32(out int n) ? n : 0;
        if (id <= 0)
            return;
        string t = Str(r, "t"),
            key = Str(r, "key"),
            cwd = Str(r, "cwd"),
            title = Str(r, "ttl"),
            have = Str(r, "have");
        var st = SfOf(id);
        if (t == "sfiles")
            lock (ttl)
                ttl[id] = title;
        Task.Run(() =>
        {
            try
            {
                lock (st)
                {
                    if (t == "sfiles")
                    {
                        SfRead(st, id, cwd, title, have);
                        return;
                    }
                    var p = st.Files.Pics.FirstOrDefault(x => x.Key == key);
                    if (p == null)
                        return;
                    if (t == "sfPic")
                        PostLater(
                            new
                            {
                                t,
                                id,
                                key,
                                data = SfPreview(p),
                            }
                        );
                    else
                        SfOpened(id, SfFile(p));
                }
            }
            catch
            {
                if (t == "sfiles")
                    SfNone(id);
                else if (t == "sfOpen")
                    SfOpened(id, "");
            }
        });
    }

    void SfNone(int id) =>
        PostLater(
            new
            {
                t = "sfiles",
                id,
                ok = false,
            }
        );

    void SfOpened(int id, string path) =>
        PostLater(
            new
            {
                t = "sfOpen",
                id,
                path,
            }
        );

    static bool SfThere(SessionFiles.Pic p) => SafePath.IsLocalDrivePath(p.Path) && File.Exists(p.Path);

    // From the record first: a picture file may have been written over since.
    string SfPreview(SessionFiles.Pic p)
    {
        var b = SessionFiles.Bytes(p, out _);
        if (b != null)
            return ImgFromBase64(Convert.ToBase64String(b), SfPreviewSize);
        return SfThere(p) ? ImgFromFile(p.Path, SfPreviewSize) : null;
    }

    // The file of a picture, or a private copy out of the record; "" = neither is there.
    static string SfFile(SessionFiles.Pic p)
    {
        if (SfThere(p))
            return p.Path;
        var b = SessionFiles.Bytes(p, out string kind);
        if (b == null)
            return "";
        Os.PrivateDir(SfDir);
        string name = Convert.ToHexString(SHA256.HashData(b)).Substring(0, 16).ToLowerInvariant(),
            path = Path.Combine(SfDir, "picture-" + name + "." + kind);
        if (File.Exists(path))
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
        else
            File.WriteAllBytes(path, b);
        foreach (var old in new DirectoryInfo(SfDir).GetFiles())
            if ((DateTime.UtcNow - old.LastWriteTimeUtc).TotalDays > SfKeepDays)
                try
                {
                    old.Delete();
                }
                catch { }
        return path;
    }

    // The record of Claude Code for exactly this session, or null.
    string RecordOf(int id, string cwd, string title)
    {
        string file = null,
            dir = SafePath.IsLocalDrivePath(cwd) ? ProjectDir(id, cwd) : null;
        string sid;
        lock (sids)
            sids.TryGetValue(id, out sid);
        if (sid != null && Guid.TryParse(sid, out _))
        {
            // Claude keeps it under the folder it was started in, which may not be the current one
            foreach (var d in new[] { dir, uiSess.StartOf(id) is string s0 ? ProjectDir(id, s0) : null })
                if (file == null && d != null && File.Exists(Path.Combine(d, sid + ".jsonl")))
                    file = Path.Combine(d, sid + ".jsonl");
        }
        else if (dir != null && Directory.Exists(dir) && title != null && title.Trim().Length > 3)
        {
            // Claude was started by hand: only a record with this title counts, the newest one could be another session's
            var f = FindTranscript(id, dir);
            if (f != null)
            {
                string own = TitleOf(f);
                if (
                    own.Length > 3
                    && (
                        own.StartsWith(title, StringComparison.OrdinalIgnoreCase)
                        || title.StartsWith(own, StringComparison.OrdinalIgnoreCase)
                    )
                )
                    file = f.FullName;
            }
        }
        return file;
    }

    void SfRead(SfState st, int id, string cwd, string title, string have)
    {
        string file = RecordOf(id, cwd, title);
        if (file == null)
        {
            SfNone(id);
            return;
        }
        if (st.File != file)
        {
            st.File = file;
            st.Files = new SessionFiles();
        }
        st.Files.Read(file);
        string sub = Path.Combine(Path.GetDirectoryName(file), Path.GetFileNameWithoutExtension(file), "subagents");
        if (Directory.Exists(sub))
            foreach (var f in new DirectoryInfo(sub).GetFiles("agent-*.jsonl").OrderByDescending(x => x.LastWriteTimeUtc).Take(SfMaxAgents))
                try
                {
                    st.Files.Read(f.FullName);
                }
                catch (IOException) { }
        string ver = Path.GetFileNameWithoutExtension(file) + ":" + st.Files.Version;
        if (ver == have)
            return;
        PostLater(
            new
            {
                t = "sfiles",
                id,
                ok = true,
                ver,
                edits = st
                    .Files.Edits.Values.OrderByDescending(e => e.At)
                    .Select(e => new
                    {
                        path = e.Path,
                        add = e.Add,
                        del = e.Del,
                        times = e.Times,
                        at = e.At,
                        made = e.New,
                        gone = !(SafePath.IsLocalDrivePath(e.Path) && File.Exists(e.Path)),
                    }),
                pics = st
                    .Files.Shown()
                    .Select(p => new
                    {
                        key = p.Key,
                        kind = p.Kind,
                        path = p.Path ?? "",
                        at = p.At,
                    }),
            }
        );
    }
}
