using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

// app\Activity.cs, the incremental transcript reader of the Activity view.
static class ActivityTests
{
    const string Use =
        "{\"type\":\"assistant\",\"timestamp\":\"2026-12-20T10:00:00.000Z\",\"message\":{\"content\":[{\"type\":\"tool_use\",\"id\":\"toolu_A\",\"name\":\"Bash\",\"input\":{\"command\":\"npm test\"}}]}}";
    const string Res =
        "{\"type\":\"user\",\"timestamp\":\"2026-12-20T10:00:02.000Z\",\"message\":{\"content\":[{\"type\":\"tool_result\",\"tool_use_id\":\"toolu_A\",\"content\":\"ok\"}]}}";
    const string Text = "{\"type\":\"assistant\",\"message\":{\"content\":[{\"type\":\"text\",\"text\":\"hello\"}]}}";
    const string Blob =
        "{\"type\":\"api-request-blob\",\"message\":{\"content\":[{\"type\":\"tool_use\",\"id\":\"toolu_A\",\"name\":\"Bash\"}]}}";

    static string Tmp(string name)
    {
        string d = Path.Combine(Path.GetTempPath(), "chilli-activity-cs");
        Directory.CreateDirectory(d);
        return Path.Combine(d, name);
    }

    static void Put(string p, string s)
    {
        File.WriteAllText(p, s, new UTF8Encoding(false));
    }

    static void Add(string p, string s)
    {
        File.AppendAllText(p, s, new UTF8Encoding(false));
    }

    static int Count(string text)
    {
        int n = 0;
        foreach (var l in text.Split('\n'))
            if (l.Length > 0)
                n++;
        return n;
    }

    public static void Run(Action<string, Func<bool>> T)
    {
        string p = Tmp("a.jsonl");
        T(
            "activity: first read passes tool lines only",
            () =>
            {
                Put(p, Use + "\n" + Text + "\n" + Blob + "\n" + Res + "\n");
                var r = ActivityTail.Read(p, 0, false);
                return r.Reset && Count(r.Text) == 2 && r.Offset == new FileInfo(p).Length && !r.More;
            }
        );
        T(
            "activity: nothing new = empty, same offset",
            () =>
            {
                long len = new FileInfo(p).Length;
                var r = ActivityTail.Read(p, len, true);
                return !r.Reset && r.Text == "" && r.Offset == len;
            }
        );
        T(
            "activity: only the new bytes are read",
            () =>
            {
                long len = new FileInfo(p).Length;
                Add(p, Use.Replace("toolu_A", "toolu_B") + "\n");
                var r = ActivityTail.Read(p, len, true);
                return !r.Reset && Count(r.Text) == 1 && r.Text.Contains("toolu_B") && !r.Text.Contains("toolu_A");
            }
        );
        T(
            "activity: a partial last line waits for its newline",
            () =>
            {
                long len = new FileInfo(p).Length;
                Add(p, Res.Substring(0, 40));
                var r1 = ActivityTail.Read(p, len, true);
                if (r1.Text != "" || r1.Offset != len)
                    return false;
                Add(p, Res.Substring(40) + "\n");
                var r2 = ActivityTail.Read(p, r1.Offset, true);
                return Count(r2.Text) == 1 && r2.Text.TrimEnd('\n') == Res;
            }
        );
        T(
            "activity: CRLF line ends accepted",
            () =>
            {
                string q = Tmp("crlf.jsonl");
                Put(q, Use + "\r\n" + Res + "\r\n");
                var r = ActivityTail.Read(q, 0, false);
                return Count(r.Text) == 2 && !r.Text.Contains("\r");
            }
        );
        T(
            "activity: truncated file (offset past the end) resets",
            () =>
            {
                long len = new FileInfo(p).Length;
                Put(p, Use + "\n");
                var r = ActivityTail.Read(p, len, true);
                return r.Reset && Count(r.Text) == 1 && r.Offset == new FileInfo(p).Length;
            }
        );
        T(
            "activity: another file resets",
            () =>
            {
                string q = Tmp("b.jsonl");
                Put(q, Res + "\n");
                var r = ActivityTail.Read(q, 5, false);
                return r.Reset && Count(r.Text) == 1;
            }
        );
        T(
            "activity: rotated file (same name, rewritten longer) with sameFile=false resets",
            () =>
            {
                Put(p, Res + "\n" + Use + "\n" + Res + "\n");
                var r = ActivityTail.Read(p, 0, false);
                return r.Reset && Count(r.Text) == 3;
            }
        );
        T(
            "activity: capped first read skips the cut first line",
            () =>
            {
                string q = Tmp("cap.jsonl");
                var sb = new StringBuilder();
                for (int i = 0; i < 50; i++)
                    sb.Append(Use.Replace("toolu_A", "toolu_" + i)).Append('\n');
                Put(q, sb.ToString());
                var r = ActivityTail.Read(q, 0, false, 1000);
                var lines = r.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                foreach (var l in lines)
                    using (JsonDocument.Parse(l)) { }
                return r.Reset
                    && lines.Length >= 3
                    && lines.Length < 10
                    && r.Text.Contains("toolu_49")
                    && r.Offset == new FileInfo(q).Length;
            }
        );
        T(
            "activity: capped first read inside a multi-byte character is safe",
            () =>
            {
                string q = Tmp("utf.jsonl");
                string u = Use.Replace("npm test", "echo \u65e5\u672c\u8a9e \u2713");
                var sb = new StringBuilder();
                for (int i = 0; i < 30; i++)
                    sb.Append(u).Append('\n');
                Put(q, sb.ToString());
                bool all = true;
                for (int cap = 900; cap < 1100; cap += 7)
                {
                    var r = ActivityTail.Read(q, 0, false, cap);
                    foreach (var l in r.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (l.Contains("\uFFFD"))
                            all = false;
                        using (JsonDocument.Parse(l)) { }
                    }
                }
                return all;
            }
        );
        T(
            "activity: chunk cap sets More and the next read continues",
            () =>
            {
                string q = Tmp("chunk.jsonl");
                var sb = new StringBuilder();
                for (int i = 0; i < 40; i++)
                    sb.Append(Use.Replace("toolu_A", "toolu_" + i)).Append('\n');
                Put(q, sb.ToString());
                var r = ActivityTail.Read(q, 0, false, 1 << 20, 2000);
                int got = Count(r.Text);
                int loops = 0;
                while (r.More && loops++ < 100)
                {
                    r = ActivityTail.Read(q, r.Offset, true, 1 << 20, 2000);
                    got += Count(r.Text);
                }
                return got == 40 && !r.More;
            }
        );
        T(
            "activity: a first read in several parts loses no line, wherever it starts",
            () =>
            {
                string q = Tmp("parts.jsonl");
                var sizes = new[] { 10, 2600, 40, 2900, 2700, 10, 6000, 2500, 20, 2950, 5 };
                var sb = new StringBuilder();
                var starts = new List<int>();
                for (int i = 0; i < sizes.Length; i++)
                {
                    starts.Add(sb.Length);
                    sb.Append(Use.Replace("toolu_A", "toolu_" + i + "_").Replace("npm test", new string('z', Math.Max(1, sizes[i] - Use.Length))));
                    sb.Append('\n');
                }
                Put(q, sb.ToString());
                for (int cap = 50; cap <= sb.Length + 50; cap += 37)
                {
                    int from = Math.Max(0, sb.Length - cap),
                        loops = 0;
                    var r = ActivityTail.Read(q, 0, false, cap, 3000, 3000);
                    string all = r.Text;
                    while (r.More && loops++ < 50)
                    {
                        r = ActivityTail.Read(q, r.Offset, true, cap, 3000, 3000);
                        all += r.Text;
                    }
                    foreach (var l in all.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                        using (JsonDocument.Parse(l)) { }
                    for (int i = 0; i < sizes.Length; i++)
                        if (starts[i] > from && all.Split("toolu_" + i + "_").Length != 2)
                            return false;
                    if (r.More || r.Offset != sb.Length)
                        return false;
                }
                return true;
            }
        );
        T(
            "activity: oversize line becomes a stub that keeps the ids, error flag and text start",
            () =>
            {
                string q = Tmp("big.jsonl");
                string big = new string('x', 300000);
                string line =
                    "{\"type\":\"user\",\"timestamp\":\"2026-12-20T10:00:09.000Z\",\"message\":{\"content\":[{\"type\":\"tool_result\",\"tool_use_id\":\"toolu_BIG\",\"is_error\":true,\"content\":\"first line\\n"
                    + big
                    + "\"}]}}";
                Put(q, Use + "\n" + line + "\n" + Res + "\n");
                var r = ActivityTail.Read(q, 0, false, 1 << 22, 1 << 22, 100000);
                var ls = r.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                if (ls.Length != 3 || r.Big != 1)
                    return false;
                using (var d = JsonDocument.Parse(ls[1]))
                {
                    var o = d.RootElement;
                    return o.GetProperty("type").GetString() == "chilli-big"
                        && o.GetProperty("results")[0].GetString() == "toolu_BIG"
                        && o.GetProperty("is_error").GetBoolean()
                        && o.GetProperty("text").GetString().StartsWith("first line\nxxx")
                        && o.GetProperty("text").GetString().Length <= ActivityTail.StubText
                        && o.GetProperty("timestamp").GetString() == "2026-12-20T10:00:09.000Z"
                        && ls[1].Length < 70000;
                }
            }
        );
        T(
            "activity: line longer than a whole chunk is stubbed and reading goes on after it",
            () =>
            {
                string q = Tmp("huge.jsonl");
                string big = new string('y', 50000);
                string line =
                    "{\"type\":\"assistant\",\"message\":{\"content\":[{\"type\":\"tool_use\",\"id\":\"toolu_W\",\"name\":\"Write\",\"input\":{\"file_path\":\"C:\\\\work\\\\a.txt\",\"content\":\""
                    + big
                    + "\"}}]}}";
                Put(q, line + "\n" + Res + "\n");
                var r = ActivityTail.Read(q, 0, false, 1 << 20, 8000, 4000);
                string all = r.Text;
                int loops = 0;
                while (r.More && loops++ < 50)
                {
                    r = ActivityTail.Read(q, r.Offset, true, 1 << 20, 8000, 4000);
                    all += r.Text;
                }
                var ls = all.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                if (ls.Length != 2)
                    return false;
                using (var d = JsonDocument.Parse(ls[0]))
                {
                    var o = d.RootElement;
                    return o.GetProperty("uses")[0].GetProperty("id").GetString() == "toolu_W"
                        && o.GetProperty("uses")[0].GetProperty("name").GetString() == "Write"
                        && o.GetProperty("file_path").GetString() == "C:\\work\\a.txt";
                }
            }
        );
        T(
            "activity: an oversize line still being written waits",
            () =>
            {
                string q = Tmp("grow.jsonl");
                Put(q, Res + "\n" + "{\"type\":\"user\",\"x\":\"" + new string('z', 20000));
                var r = ActivityTail.Read(q, 0, false, 1 << 20, 4000, 2000);
                int loops = 0;
                while (r.More && loops++ < 20)
                    r = ActivityTail.Read(q, r.Offset, true, 1 << 20, 4000, 2000);
                long at = r.Offset;
                Add(q, "\"}\n");
                var r2 = ActivityTail.Read(q, at, true, 1 << 20, 4000, 2000);
                return at == Res.Length + 1 && r2.Offset == new FileInfo(q).Length && r2.Text == ""; // not a tool line: dropped, but the offset moved past it
            }
        );
        T(
            "activity: empty file",
            () =>
            {
                string q = Tmp("empty.jsonl");
                Put(q, "");
                var r = ActivityTail.Read(q, 0, false);
                return r.Text == "" && r.Offset == 0;
            }
        );
        T(
            "activity: JsonText decodes escapes and stops at the cap",
            () =>
                ActivityTail.JsonText("a\\nb\\\"c\\u00e9\\\\d\"rest", 0, 100) == "a\nb\"c\u00e9\\d"
                && ActivityTail.JsonText("abcdef", 0, 3) == "abc"
        );

        string tmp = Path.GetTempPath();
        T(
            "activity: background output under %TEMP% allowed",
            () => ActivityTail.IsAllowedOutputPath(Path.Combine(tmp, "claude", "tasks", "b1.output"), tmp)
        );
        T(
            "activity: background output outside %TEMP% refused",
            () =>
                !ActivityTail.IsAllowedOutputPath("C:\\Windows\\win.ini", tmp)
                && !ActivityTail.IsAllowedOutputPath("C:\\Users\\x\\secret.output", tmp)
        );
        T(
            "activity: background output with .. refused",
            () => !ActivityTail.IsAllowedOutputPath(Path.Combine(tmp, "..", "..", "x.output"), tmp)
        );
        T("activity: background output other extension refused", () => !ActivityTail.IsAllowedOutputPath(Path.Combine(tmp, "x.txt"), tmp));
        T("activity: background output UNC refused", () => !ActivityTail.IsAllowedOutputPath("\\\\host\\share\\x.output", tmp));
        T(
            "activity: tail reads the last bytes, cut line dropped",
            () =>
            {
                string q = Tmp("t.output");
                var sb = new StringBuilder();
                for (int i = 0; i < 2000; i++)
                    sb.Append("line " + i + "\n");
                Put(q, sb.ToString());
                long size;
                string t = ActivityTail.Tail(q, 500, out size);
                return t.EndsWith("line 1999\n") && t.StartsWith("line ") && t.Length <= 500 && size == new FileInfo(q).Length;
            }
        );
        T(
            "activity: sub-agent path from valid ids",
            () =>
                ActivityTail.SubagentPath("C:\\p\\f", "d3f20dc2-fa78-45e5-b17b-043a3e11ce74", "a9a51e0675331d4af")
                == "C:\\p\\f\\d3f20dc2-fa78-45e5-b17b-043a3e11ce74\\subagents\\agent-a9a51e0675331d4af.jsonl"
        );
        T(
            "activity: sub-agent path refuses odd ids",
            () =>
                ActivityTail.SubagentPath("C:\\p", "..\\..\\x", "a1") == null
                && ActivityTail.SubagentPath("C:\\p", "d3f20dc2-fa78-45e5-b17b-043a3e11ce74", "..\\a") == null
                && ActivityTail.SubagentPath("C:\\p", "d3f20dc2-fa78-45e5-b17b-043a3e11ce74", "") == null
        );
    }
}
