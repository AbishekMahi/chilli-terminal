using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

// "While you were away", window side. The page (web/away.js) asks once per session when the user comes back; nothing
// polls.
// {t:"away"} gives the new lines of the record and the changed files, {t:"awayGone"} says which files no longer
// exist.
// The record is used only when it is certainly the one of this session, or a test result of another session could
// show here.
partial class MainForm
{
    const long AwayCap = 6L * 1024 * 1024,
        AwaySubCap = 1536 * 1024,
        AwayTotal = 9L * 1024 * 1024;
    const int AwaySubs = 20,
        AwayMaxPaths = 300,
        AwayTitleLooks = 25,
        AwayMinTitle = 4;

    void OnAway(JsonElement r)
    {
        string S(string key)
        {
            return r.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
        }
        long L(string key)
        {
            return r.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long x) ? x : 0;
        }
        long rid = L("rid"),
            since = L("since");
        int id = (int)Math.Clamp(L("id"), 0, int.MaxValue);
        if (S("t") == "awayGone")
        {
            var paths = new List<string>();
            if (r.TryGetProperty("paths", out var pa) && pa.ValueKind == JsonValueKind.Array)
                foreach (var x in pa.EnumerateArray())
                    if (x.ValueKind == JsonValueKind.String && paths.Count < AwayMaxPaths)
                        paths.Add(x.GetString());
            Task.Run(() =>
            {
                var gone = paths.Where(p => SafePath.IsPlainFilePath(p) && !File.Exists(p)).ToList();
                PostLater(
                    new
                    {
                        t = "awayGone",
                        rid,
                        gone,
                    }
                );
            });
            return;
        }
        string cwd = S("cwd"),
            title = S("ttl");
        bool claude = r.TryGetProperty("claude", out var cv) && cv.ValueKind == JsonValueKind.True;
        Task.Run(() =>
        {
            string session = "none";
            bool partial = false;
            var texts = new List<string>();
            try
            {
                if (claude)
                    session = AwayTranscript(id, cwd, title, since, texts, out partial);
            }
            catch
            {
                session = "none";
                texts.Clear();
            }
            var folder = AwayFacts.Folder(cwd, since, GitTrust.Has);
            PostLater(
                new
                {
                    t = "away",
                    rid,
                    id,
                    session,
                    partial,
                    texts,
                    folder,
                }
            );
        });
    }

    // "ok" = certain, "stale" = the record stopped before since (after /clear Claude writes a new one), or "none".
    string AwayTranscript(int id, string cwd, string title, long since, List<string> texts, out bool partial)
    {
        partial = false;
        if (!SafePath.IsLocalDrivePath(cwd))
            return "none";
        string dir = ProjectDir(cwd);
        if (!Directory.Exists(dir))
            return "none";
        string sid;
        HashSet<string> others;
        lock (sids)
        {
            sids.TryGetValue(id, out sid);
            others = new HashSet<string>(sids.Where(kv => kv.Key != id).Select(kv => kv.Value), StringComparer.OrdinalIgnoreCase);
        }
        FileInfo fi = null;
        bool had = false;
        if (sid != null && Regex.IsMatch(sid, "^[0-9A-Fa-f-]{36}$"))
        {
            var f0 = new FileInfo(Path.Combine(dir, sid + ".jsonl"));
            if (f0.Exists)
            {
                had = true;
                if (AwayFacts.Ms(f0.LastWriteTimeUtc) > since)
                    fi = f0;
            }
        }
        if (fi == null && title.Trim().Length >= AwayMinTitle)
        {
            var same = new DirectoryInfo(dir)
                .GetFiles("*.jsonl")
                .Where(f => AwayFacts.Ms(f.LastWriteTimeUtc) > since && !others.Contains(Path.GetFileNameWithoutExtension(f.Name)))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Take(AwayTitleLooks)
                .Where(f => TitleOf(f).Equals(title.Trim(), StringComparison.OrdinalIgnoreCase))
                .Take(2)
                .ToList();
            if (same.Count == 1)
                fi = same[0];
        }
        if (fi == null)
            return had ? "stale" : "none";
        partial |= AwayRead(fi, texts, AwayCap);
        // the edits and test runs of sub-agents count too; they have their own records
        string sub = Path.Combine(dir, Path.GetFileNameWithoutExtension(fi.Name), "subagents");
        if (Directory.Exists(sub) && (new DirectoryInfo(sub).Attributes & FileAttributes.ReparsePoint) == 0)
        {
            var subs = new DirectoryInfo(sub).GetFiles("agent-*.jsonl").OrderByDescending(f => f.LastWriteTimeUtc).ToList();
            if (subs.Count > AwaySubs)
                partial = true;
            foreach (var s in subs.Take(AwaySubs))
                if (texts.Sum(x => (long)x.Length) > AwayTotal)
                {
                    partial = true;
                    break;
                }
                else
                    partial |= AwayRead(s, texts, AwaySubCap);
        }
        return "ok";
    }

    // The end of the record; true = there was more before it.
    static bool AwayRead(FileInfo f, List<string> texts, long cap)
    {
        var res = ActivityTail.Read(f.FullName, 0, false, cap, cap);
        texts.Add(res.Text);
        return res.Size > cap || res.More;
    }
}
