using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

// Reads the record of a Claude Code session (<projects>/<folder>/<session>.jsonl) for the activity view: only the
// bytes added since the last look, only whole lines, and only lines with a tool call or its result. The page
// (web/activity-model.js) reads their content.
// The record is untrusted text: nothing here runs or follows it, except the two guarded helpers below for the output
// file of a background command and the record of a sub-agent.
static class ActivityTail
{
    public const long InitialCap = 3L * 1024 * 1024; // how far back the first read of a file starts
    public const long ChunkCap = 1024 * 1024; // one read. More at once needs buffers that .NET keeps for minutes
    public const int LineCap = 1024 * 1024; // a longer line becomes a small stub
    public const int StubText = 64 * 1024; // text kept of such a line
    public const long ScanCap = 256L * 1024 * 1024; // how far to look for its end
    const byte Lf = (byte)'\n',
        Cr = (byte)'\r';
    const int MaxStubIds = 50,
        MaxStubPath = 2048,
        MaxNotice = 64 * 1024,
        MaxPartialLine = 4096, // a cut first line longer than this is shown
        ClockSlackMs = 1500; // an output file can be a little older than the time in the record

    public class Result
    {
        // complete lines, each with '\n'
        public string Text = "";

        // where the next read starts
        public long Offset;

        // the page must drop what it has
        public bool Reset;
        public long Size;

        // there is more to read at once
        public bool More;
        public int Lines;

        // lines turned into stubs
        public int Big;
    }

    // sameFile: the last answer was for this same file. offset: its last Offset (0 = first read).
    public static Result Read(
        string path,
        long offset,
        bool sameFile,
        long initialCap = InitialCap,
        long chunkCap = ChunkCap,
        int lineCap = LineCap
    )
    {
        var res = new Result();
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            long len = fs.Length;
            res.Size = len;
            // a file that got shorter was written anew
            bool reset = !sameFile || offset <= 0 || offset > len;
            res.Reset = reset;
            long start = reset ? Math.Max(0, len - initialCap) : offset;
            if (start >= len)
            {
                res.Offset = len;
                return res;
            }
            long end = Math.Min(len, start + chunkCap);
            byte[] buf = ReadRange(fs, start, (int)(end - start));
            int from = 0;
            if (reset && start > 0)
            {
                // starts in the middle of a line, maybe of a character: go to the next line
                int first = Array.IndexOf(buf, Lf);
                if (first < 0)
                {
                    long next = end < len ? FindNewline(fs, end, len) : -1;
                    res.Offset = next < 0 ? 0 : next + 1; // 0 = that line is still being written: looked at anew next time
                    res.More = next >= 0 && next + 1 < len;
                    return res;
                }
                from = first + 1;
            }
            int lastNl = Array.LastIndexOf(buf, Lf);
            // no whole line: a line still being written is read again next time
            if (lastNl < from)
            {
                long lineStart = start + from;
                if (end < len)
                {
                    // it does not end in this read: taken by itself, whole or as a stub
                    long nl = FindNewline(fs, end, len);
                    if (nl < 0)
                    {
                        res.Offset = lineStart;
                        return res;
                    }
                    var sb0 = new StringBuilder();
                    byte[] whole = ReadRange(fs, lineStart, (int)Math.Min(nl - lineStart, lineCap));
                    AddLine(sb0, whole, 0, whole.Length, nl - lineStart, lineCap, res);
                    res.Text = sb0.ToString();
                    res.Offset = nl + 1;
                    res.More = nl + 1 < len;
                    return res;
                }
                res.Offset = lineStart;
                return res;
            }
            var sb = new StringBuilder();
            int s = from;
            for (int i = from; i <= lastNl; i++)
            {
                if (buf[i] != Lf)
                    continue;
                int n = i - s;
                if (n > 0 && buf[s + n - 1] == Cr)
                    n--;
                if (n > 0)
                    AddLine(sb, buf, s, n, n, lineCap, res);
                s = i + 1;
            }
            res.Text = sb.ToString();
            res.Offset = start + lastNl + 1;
            res.More = res.Offset < len;
            return res;
        }
    }

    static byte[] ReadRange(FileStream fs, long start, int count)
    {
        fs.Seek(start, SeekOrigin.Begin);
        var b = new byte[count];
        int n = fs.ReadAtLeast(b, count, false);
        if (n < count)
            Array.Resize(ref b, n);
        return b;
    }

    static long FindNewline(FileStream fs, long from, long len)
    {
        var b = new byte[65536];
        long pos = from,
            stop = Math.Min(len, from + ScanCap);
        fs.Seek(pos, SeekOrigin.Begin);
        while (pos < stop)
        {
            int r = fs.Read(b, 0, (int)Math.Min(b.Length, stop - pos));
            if (r <= 0)
                break;
            int i = Array.IndexOf(b, Lf, 0, r);
            if (i >= 0)
                return pos + i;
            pos += r;
        }
        return -1;
    }

    // n bytes of the line are in the buffer from s on; fullLen is its real length.
    static void AddLine(StringBuilder sb, byte[] buf, int s, int n, long fullLen, int lineCap, Result res)
    {
        if (fullLen > lineCap)
        {
            string head = Encoding.UTF8.GetString(buf, s, Math.Min(n, lineCap));
            if (!IsToolLine(head))
                return;
            sb.Append(Stub(head, fullLen)).Append('\n');
            res.Lines++;
            res.Big++;
            return;
        }
        string line = Encoding.UTF8.GetString(buf, s, n);
        if (!IsToolLine(line))
            return;
        sb.Append(line).Append('\n');
        res.Lines++;
    }

    // An unescaped "type":"tool_use" can only be structure: inside a text the quotes are escaped. The api-request
    // lines repeat what is already there.
    public static bool IsToolLine(string line)
    {
        // Claude Code reports the end of a background command in a message of its own
        if (
            line.Length < MaxNotice
            && line.IndexOf("<task-notification>", StringComparison.Ordinal) >= 0
            && (
                line.IndexOf("\"type\":\"queue-operation\"", StringComparison.Ordinal) >= 0
                || line.IndexOf("\"type\":\"user\"", StringComparison.Ordinal) >= 0
                || line.IndexOf("\"type\":\"attachment\"", StringComparison.Ordinal) >= 0
            )
        )
            return true;
        if (
            line.IndexOf("\"type\":\"tool_use\"", StringComparison.Ordinal) < 0
            && line.IndexOf("\"type\":\"tool_result\"", StringComparison.Ordinal) < 0
        )
            return false;
        if (line.IndexOf("\"type\":\"api-request", StringComparison.Ordinal) >= 0)
            return false;
        return true;
    }

    static readonly Regex UseRe = new Regex(
        "\"type\":\"tool_use\",\"id\":\"([A-Za-z0-9_-]{1,100})\",\"name\":\"([A-Za-z0-9_.:-]{1,100})\""
    );
    static readonly Regex ResRe = new Regex("\"tool_use_id\":\"([A-Za-z0-9_-]{1,100})\"");
    static readonly Regex TsRe = new Regex("\"timestamp\":\"([0-9T:.Z+-]{10,40})\"");
    static readonly Regex PathRe = new Regex("\"file_path\":\"((?:[^\"\\\\]|\\\\.){1,2048})\"");

    // A small JSON line in place of one that is too long. It keeps the ids that pair a call with its result, the
    // error flag, the time and the start of the text, so the entry does not stay "running".
    public static string Stub(string head, long bytes)
    {
        var o = new Dictionary<string, object> { ["type"] = "chilli-big", ["bytes"] = bytes };
        var uses = new List<object>();
        foreach (Match m in UseRe.Matches(head))
        {
            uses.Add(new Dictionary<string, string> { ["id"] = m.Groups[1].Value, ["name"] = m.Groups[2].Value });
            if (uses.Count >= MaxStubIds)
                break;
        }
        var results = new List<string>();
        foreach (Match m in ResRe.Matches(head))
        {
            if (!results.Contains(m.Groups[1].Value))
                results.Add(m.Groups[1].Value);
            if (results.Count >= MaxStubIds)
                break;
        }
        if (uses.Count > 0)
            o["uses"] = uses;
        if (results.Count > 0)
            o["results"] = results;
        var ts = TsRe.Match(head);
        if (ts.Success)
            o["timestamp"] = ts.Groups[1].Value;
        var fp = PathRe.Match(head);
        if (fp.Success)
            o["file_path"] = JsonText(head, fp.Groups[1].Index, MaxStubPath);
        if (head.IndexOf("\"is_error\":true", StringComparison.Ordinal) >= 0)
            o["is_error"] = true;
        string text = "";
        foreach (var key in new[] { "\"stdout\":\"", "\"content\":\"", "\"text\":\"" })
        {
            int i = head.IndexOf(key, StringComparison.Ordinal);
            if (i >= 0)
            {
                text = JsonText(head, i + key.Length, StubText);
                if (text.Length > 0)
                    break;
            }
        }
        if (text.Length > 0)
            o["text"] = text;
        return JsonSerializer.Serialize(o);
    }

    // The JSON text that starts at i, just after its opening quote; at most max characters.
    public static string JsonText(string s, int i, int max)
    {
        var sb = new StringBuilder();
        while (i < s.Length && sb.Length < max)
        {
            char c = s[i++];
            if (c == '"')
                break;
            if (c != '\\')
            {
                sb.Append(c);
                continue;
            }
            if (i >= s.Length)
                break;
            char e = s[i++];
            switch (e)
            {
                case 'n':
                    sb.Append('\n');
                    break;
                case 't':
                    sb.Append('\t');
                    break;
                case 'r':
                    sb.Append('\r');
                    break;
                case 'b':
                case 'f':
                    break;
                case 'u':
                    if (i + 4 <= s.Length && int.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, null, out int cp))
                    {
                        sb.Append((char)cp);
                        i += 4;
                    }
                    else
                        i = s.Length;
                    break;
                default:
                    sb.Append(e);
                    break;
            }
        }
        return sb.ToString();
    }

    // ---- Output of background commands ----
    // The path comes from the record, so it is read only when it is a plain local .output file below the temp folder.
    public static bool IsAllowedOutputPath(string p, string tempRoot)
    {
        if (!SafePath.IsPlainFilePath(p) || string.IsNullOrEmpty(tempRoot))
            return false;
        if (!p.EndsWith(".output", StringComparison.OrdinalIgnoreCase))
            return false;
        string full,
            root;
        try
        {
            full = Path.GetFullPath(p);
            root = Path.GetFullPath(tempRoot);
        }
        catch
        {
            return false;
        }
        if (!root.EndsWith(Os.Sep))
            root += Os.Sep;
        return full.StartsWith(root, Os.Names) && full.IndexOf(Os.Sep + ".." + Os.Sep, StringComparison.Ordinal) < 0;
    }

    // Also: neither the file nor a folder on the way is a link.
    public static bool IsPlainOutput(string p, string root)
    {
        if (!IsAllowedOutputPath(p, root))
            return false;
        try
        {
            var f = new FileInfo(Path.GetFullPath(p));
            if (!f.Exists || f.LinkTarget != null)
                return false;
            string stop = Os.NoEnd(Path.GetFullPath(root));
            for (var d = f.Directory; d != null && d.FullName.Length > stop.Length; d = d.Parent)
                if (d.LinkTarget != null)
                    return false;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static string Tail(string path, int maxBytes, out long size)
    {
        size = 0;
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            size = fs.Length;
            long start = Math.Max(0, size - maxBytes);
            var b = ReadRange(fs, start, (int)(size - start));
            int from = 0;
            if (start > 0)
            {
                int nl = Array.IndexOf(b, Lf);
                if (nl >= 0 && nl < MaxPartialLine)
                    from = nl + 1;
            }
            return Encoding.UTF8.GetString(b, from, b.Length - from);
        }
    }

    // The nth output file written since start in the folder of this session, oldest first, without links and without
    // those in skip.
    public static string LiveFile(IEnumerable<string> temps, string project, string session, long start, int nth, HashSet<string> skip)
    {
        if (
            string.IsNullOrEmpty(project)
            || project.IndexOfAny(new[] { '/', '\\', '.' }) >= 0
            || session == null
            || !SidRe.IsMatch(session)
        )
            return null;
        foreach (string root in temps)
        foreach (string top in new[] { root, Path.Combine(root, "claude") })
        {
            var d = new DirectoryInfo(Path.Combine(top, project, session, "tasks"));
            if (!d.Exists)
                continue;
            var l = new List<FileInfo>();
            foreach (var f in d.GetFiles("*.output"))
                if (
                    f.LinkTarget == null
                    && !skip.Contains(f.FullName)
                    && new DateTimeOffset(f.CreationTimeUtc).ToUnixTimeMilliseconds() >= start - ClockSlackMs
                )
                    l.Add(f);
            l.Sort((a, b) => a.CreationTimeUtc.CompareTo(b.CreationTimeUtc));
            if (nth >= 0 && nth < l.Count)
                return l[nth].FullName;
        }
        return null;
    }

    // The text from byte from on. at = where it really starts, next = where to go on, never inside a character.
    public static string From(string path, long from, int max, out long at, out long next, out long size)
    {
        at = next = size = 0;
        // empty, or a pipe: opening one would wait for ever
        if (new FileInfo(path).Length == 0)
            return "";
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            size = fs.Length;
            if (from < 0 || from > size)
                from = 0;
            bool cut = size - from > max;
            at = cut ? size - max : from;
            var b = ReadRange(fs, at, (int)(size - at));
            int s = 0,
                n = b.Length;
            if (cut)
            {
                while (s < n && s < 4 && (b[s] & 0xC0) == 0x80)
                    s++;
                int nl = Array.IndexOf(b, Lf, 0, Math.Min(n, MaxPartialLine));
                if (nl >= 0)
                    s = nl + 1;
            }
            n -= CutCharacter(b, s, n);
            next = at + n;
            at += s;
            return Encoding.UTF8.GetString(b, s, n - s);
        }
    }

    // How many bytes at the end of b belong to a character that is not complete yet.
    static int CutCharacter(byte[] b, int start, int end)
    {
        for (int back = 1; back <= 3 && back <= end - start; back++)
        {
            byte c = b[end - back];
            bool continues = (c & 0xC0) == 0x80;
            if (continues)
                continue;
            int length =
                c >= 0xF0 ? 4
                : c >= 0xE0 ? 3
                : c >= 0xC0 ? 2
                : 1;
            return back < length ? back : 0;
        }
        return 0;
    }

    // ---- Records of sub-agents: <projects>/<folder>/<session>/subagents/agent-<id>.jsonl ----
    static readonly Regex SidRe = new Regex("^[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\\z");
    static readonly Regex AgentRe = new Regex("^[A-Za-z0-9]{1,64}\\z");

    public static string SubagentPath(string projectDir, string sessionId, string agentId)
    {
        if (string.IsNullOrEmpty(projectDir) || sessionId == null || agentId == null)
            return null;
        if (!SidRe.IsMatch(sessionId) || !AgentRe.IsMatch(agentId))
            return null;
        return Path.Combine(projectDir, sessionId, "subagents", "agent-" + agentId + ".jsonl");
    }
}
