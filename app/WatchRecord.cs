using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

// Checks a Claude Code question against Claude's own session record before a watcher may answer yes. The screen cannot show
// where a wrapped command had a line break, so the exact call comes from the record (the .jsonl file that Claude writes
// before it asks) and the screen must show the same call. Whatever is unclear is not verified; WatchPolicy decides the rest.
static class WatchRecord
{
    public sealed class Call
    {
        public string Id,
            Name,
            Cwd;
        public JsonObject Input;
        public bool Moved; // an earlier call of the same message may have changed the folder
    }

    public sealed class Verdict
    {
        public bool Ok;
        public string Reason = "",
            CallId = "",
            Cwd = "";
        public List<string> Lines = new List<string>();
    }

    public const int MaxTail = 4 * 1024 * 1024;

    static Verdict No(string r)
    {
        return new Verdict { Reason = r };
    }

    static string S(JsonNode n)
    {
        return n is JsonValue v && v.TryGetValue(out string s) ? s : null;
    }

    // Not there, or a plain false.
    static bool Off(JsonNode n)
    {
        return n == null || (n is JsonValue v && v.TryGetValue(out bool b) && !b);
    }

    static bool True(JsonNode n)
    {
        return n is JsonValue v && v.TryGetValue(out bool b) && b;
    }

    // For these reasons the watcher may never answer, even after an Approve: the user answers in the session itself.
    static readonly HashSet<string> Final = new HashSet<string>
    {
        "hidden-text",
        "claude-warning",
        "no-record",
        "record-mismatch",
        "record-unclear",
        "unusual-call",
        "no-plain-yes",
        "unknown-tool",
        "report-only",
        "not-alone",
    };

    public static bool OwnerMayApprove(string reason)
    {
        return !Final.Contains(reason ?? "");
    }

    static readonly Regex CdRe = new Regex(
        @"(^|[^\w-])(cd|chdir|pushd|popd|sl|set-location|push-location|pop-location)($|[^\w-])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    );

    // The calls of the newest assistant message that have no result yet; null when the record cannot be trusted now.
    // cut: the text starts in the middle of the file, so its first line is thrown away.
    public static List<Call> Pending(string text, bool cut)
    {
        if (string.IsNullOrEmpty(text) || !text.EndsWith("\n"))
            return null; // half a line at the end: Claude is still writing
        if (cut)
        {
            int k = text.IndexOf('\n');
            text = text.Substring(k + 1);
        }
        var calls = new List<Call>();
        bool moved = false;
        string msg = null;
        var done = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            foreach (var raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0)
                    continue;
                var o = JsonNode.Parse(line) as JsonObject;
                if (o == null)
                    return null;
                string type = S(o["type"]);
                if (type != "assistant" && type != "user")
                    continue; // other entries repeat calls in other forms
                if (True(o["isSidechain"]))
                    continue; // a helper agent's own work
                var m = o["message"] as JsonObject;
                if (m == null)
                    return null;
                if (type == "user")
                {
                    // A result ends its call; a new message from the user ends all of them.
                    if (m["content"] is JsonArray ua && ua.Any(b => S(b?["type"]) == "tool_result"))
                    {
                        foreach (var b in ua)
                        {
                            string id = S(b?["tool_use_id"]);
                            if (id != null)
                                done.Add(id);
                        }
                    }
                    else if (!True(o["isMeta"]))
                    {
                        calls.Clear();
                        msg = null;
                    }
                    continue;
                }
                string mid = S(m["id"]);
                if (string.IsNullOrEmpty(mid))
                    return null;
                if (mid != msg)
                {
                    calls.Clear();
                    moved = false;
                    msg = mid;
                }
                if (m["content"] is JsonArray ca)
                    foreach (var b in ca)
                    {
                        if (S(b?["type"]) != "tool_use")
                            continue;
                        string id = S(b["id"]),
                            name = S(b["name"]);
                        if (
                            id == null
                            || !Regex.IsMatch(id, @"^[\w-]{1,80}\z")
                            || string.IsNullOrEmpty(name)
                            || !(b["input"] is JsonObject inp)
                        )
                            return null;
                        calls.RemoveAll(c => c.Id == id);
                        calls.Add(
                            new Call
                            {
                                Id = id,
                                Name = name,
                                Cwd = S(o["cwd"]),
                                Input = inp,
                                Moved = moved,
                            }
                        );
                        if (S(inp["command"]) is string cm && CdRe.IsMatch(cm))
                            moved = true;
                    }
            }
        }
        catch
        {
            return null; // a broken line or a double key
        }
        return calls.Where(c => !done.Contains(c.Id)).ToList();
    }

    const int MaxShownText = 8000;

    // Do these screen rows show exactly this text? They may only differ in where the screen wrapped it.
    public static bool Shows(IList<string> rows, string text)
    {
        if (rows == null || rows.Count == 0 || string.IsNullOrEmpty(text) || text.Length > MaxShownText)
            return false;
        foreach (char c in text)
            if (c != '\n' && (c < 0x20 || c > 0x7e))
                return false; // the screen cannot prove tabs, escapes and look-alike letters
        int r = 0;
        foreach (var line in text.Split('\n'))
        {
            if (line.Length != line.TrimEnd().Length)
                return false; // nobody can see spaces at the end
            if (line.Length == 0)
            {
                if (r >= rows.Count || rows[r].Trim().Length > 0)
                    return false;
                r++;
                continue;
            }
            int p = 0;
            bool first = true;
            while (p < line.Length)
            {
                if (r >= rows.Count)
                    return false;
                string row = rows[r].TrimEnd();
                if (row.Length == 0)
                    return false;
                if (!first)
                {
                    while (p < line.Length && line[p] == ' ')
                        p++;
                    row = row.TrimStart();
                }
                if (row.Length == 0 || string.CompareOrdinal(line, p, row, 0, row.Length) != 0)
                    return false;
                p += row.Length;
                first = false;
                r++;
            }
        }
        return r == rows.Count;
    }

    static string Bare(string s)
    {
        return Regex.Replace(s ?? "", @"\s+", "");
    }

    static bool Printable(string s)
    {
        return s != null && s.All(c => c >= 0x20 && c <= 0x7e);
    }

    static bool OnlyKeys(JsonObject o, params string[] keys)
    {
        return o.All(kv => Array.IndexOf(keys, kv.Key) >= 0);
    }

    // q is what the page read from the screen. Never returns null: Ok is false and Reason says why.
    public static Verdict Verify(JsonNode q, List<Call> pending)
    {
        try
        {
            if (!(q is JsonObject d) || !True(d["real"]) || !True(d["whole"]))
                return No("hidden-text");
            string header = S(d["header"]) ?? "",
                about = S(d["about"]) ?? "",
                question = S(d["question"]) ?? "";
            if (!string.IsNullOrEmpty(S(d["note"]) ?? "?"))
                return No("claude-warning"); // Claude itself says that something cannot be checked
            if (
                !(d["options"] is JsonArray op)
                || op.Count < 2
                || S(op[0]?["label"]) != "Yes"
                || op.Count(x => S(x?["label"]) == "Yes") != 1
            )
                return No("no-plain-yes");
            if (!(d["rows"] is JsonArray ra))
                return No("hidden-text");
            var rows = ra.Select(S).ToList();
            if (rows.Any(x => x == null))
                return No("hidden-text");
            // Exactly one of these four: "Bash command (unsandboxed)", for example, is another question.
            string name =
                header == "Bash command" ? "Bash"
                : header == "PowerShell command" ? "PowerShell"
                : header == "Create file" ? "Write"
                : header == "Edit file" ? "Edit"
                : null;
            if (name == null)
                return No("unknown-tool");
            if (pending == null || pending.Count == 0)
                return No("no-record");
            var hits = new List<Verdict>();
            string why = "record-mismatch";
            var same = pending.Where(c => c.Name == name).ToList();
            // A new file or an edit is not shown exactly enough to tell two open ones apart.
            if ((name == "Write" || name == "Edit") && same.Count > 1)
                return No("record-unclear");
            bool odd = false; // a call that is on the screen but may not be answered
            foreach (var c in same)
            {
                var v = name == "Bash" || name == "PowerShell" ? Command(c, about, question, rows) : FileCall(c, about, question, rows);
                if (v.Ok)
                    hits.Add(v);
                else if (v.Reason != "record-mismatch")
                {
                    odd = true;
                    why = v.Reason;
                }
            }
            if (hits.Count == 0)
                return No(why);
            if (odd)
                return No("record-unclear");
            // Two calls that look the same must be the same.
            if (hits.Any(h => !h.Lines.SequenceEqual(hits[0].Lines) || h.Cwd != hits[0].Cwd))
                return No("record-unclear");
            return hits[0];
        }
        catch
        {
            return No("record-unclear");
        }
    }

    static bool FullDir(string cwd)
    {
        return Printable(cwd) && SafePath.IsLocalDrivePath(cwd);
    }

    static Verdict Command(Call c, string about, string question, List<string> rows)
    {
        string cmd = S(c.Input["command"]);
        if (cmd == null || question != "Do you want to proceed?")
            return No("record-mismatch");
        // The description is compared on its own, never as a part of the command.
        if (Bare(S(c.Input["description"]) ?? "") != Bare(about))
            return No("record-mismatch");
        if (!Shows(rows, cmd))
            return No("record-mismatch");
        if (!OnlyKeys(c.Input, "command", "description", "timeout", "run_in_background"))
            return No("unusual-call"); // such as dangerouslyDisableSandbox
        if (!Off(c.Input["run_in_background"]))
            return No("unusual-call");
        if (cmd.Trim('\n') != cmd)
            return No("unusual-call"); // an empty first or last line
        if (c.Moved || !FullDir(c.Cwd))
            return No("record-unclear");
        return new Verdict
        {
            Ok = true,
            CallId = c.Id,
            Cwd = c.Cwd,
            Lines = cmd.Split('\n').ToList(),
        };
    }

    static Verdict FileCall(Call c, string about, string question, List<string> rows)
    {
        string path = S(c.Input["file_path"]),
            text = S(c.Input[c.Name == "Write" ? "content" : "new_string"]);
        if (path == null || text == null || !Printable(path) || c.Moved || !FullDir(c.Cwd))
            return No("record-unclear");
        if (c.Name == "Write" ? text.Trim().Length == 0 : string.IsNullOrEmpty(S(c.Input["old_string"])) || !Off(c.Input["replace_all"]))
            return No("unusual-call"); // the screen does not show everything
        if (c.Name == "Edit")
            text = S(c.Input["old_string"]) + "\n" + text;
        if (
            !(
                c.Name == "Write"
                    ? OnlyKeys(c.Input, "file_path", "content")
                    : OnlyKeys(c.Input, "file_path", "old_string", "new_string", "replace_all")
            )
        )
            return No("unusual-call");
        if (!SafePath.IsLocalDrivePath(path) || about.Length == 0 || !Printable(about))
            return No("record-mismatch");
        string full = Path.GetFullPath(path),
            shown = Os.Mac ? about : about.Replace('/', '\\');
        if (
            !string.Equals(
                Path.GetFullPath((Os.Mac ? shown[0] == '/' : shown.Length > 2 && shown[1] == ':') ? shown : Path.Combine(c.Cwd, shown)),
                full,
                Os.Names
            )
        )
            return No("record-mismatch");
        if (question != (c.Name == "Write" ? "Do you want to create " : "Do you want to make this edit to ") + Path.GetFileName(full) + "?")
            return No("record-mismatch");
        // Every line that is written or replaced must be on the screen, line numbers and wrapping aside.
        string seen = string.Concat(rows.Select(Bare));
        foreach (var l in text.Split('\n'))
        {
            string b = Bare(l);
            if (b.Length > 0 && !seen.Contains(b, StringComparison.Ordinal))
                return No("record-mismatch");
            if (l.Any(x => (x < 0x20 && x != '\t' && x != '\r') || (x >= 0x7f && x <= 0x9f) || TextClean.IsInvisible(x)))
                return No("hidden-text");
        }
        return new Verdict
        {
            Ok = true,
            CallId = c.Id,
            Cwd = c.Cwd,
            Lines = new List<string> { full },
        };
    }

    // The open calls at the end of a record file, or null when it cannot be read. Claude may keep writing to it.
    public static List<Call> Read(string file)
    {
        try
        {
            using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                long len = fs.Length,
                    take = Math.Min(len, MaxTail);
                fs.Seek(len - take, SeekOrigin.Begin);
                var b = new byte[take];
                fs.ReadExactly(b);
                return Pending(Encoding.UTF8.GetString(b), len > take);
            }
        }
        catch
        {
            return null;
        }
    }
}
