using System;
using System.IO;
using System.Linq;
using System.Text;

// app\Transcript.cs: title, context use and chat messages out of a record of Claude Code.
static class TranscriptTests
{
    static string dir;

    static string Record(params string[] lines)
    {
        string file = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".jsonl");
        File.WriteAllText(file, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
        return file;
    }

    static string Said(string role, string text)
    {
        return "{\"type\":\"" + role + "\",\"message\":{\"content\":[{\"type\":\"text\",\"text\":\"" + text + "\"}]}}";
    }

    static string Answer(int tokens, string more = "")
    {
        return "{\"type\":\"assistant\","
            + more
            + "\"message\":{\"model\":\"m\",\"usage\":{\"input_tokens\":"
            + tokens
            + ",\"cache_read_input_tokens\":7,\"output_tokens\":2},\"content\":[]}}";
    }

    static string Texts(string file, ref long offset)
    {
        var messages = Transcript.Chat(file, ref offset, (data, path) => data);
        return messages == null
            ? null
            : string.Join(
                "|",
                messages.Select(m => m.r + ":" + string.Join("+", m.blocks.Select(b => b.k + "=" + (b.text ?? b.data ?? b.sum))))
            );
    }

    static string Texts(string file)
    {
        long offset = 0;
        return Texts(file, ref offset);
    }

    public static void Run(Action<string, Func<bool>> T)
    {
        dir = Path.Combine(Path.GetTempPath(), "chilli-transcript-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string filler = Said("user", new string('x', 90000));
            T(
                "title: the newest one counts",
                () => Transcript.Title(Record("{\"aiTitle\":\"old\"}", "{\"customTitle\":\"a \\\"b\\\" é\"}")) == "a \"b\" é"
            );
            T("title: none, no file", () => Transcript.Title(Record("{}")) == "" && Transcript.Title(Path.Combine(dir, "none")) == "");
            T(
                "title: one that is still being written is skipped",
                () => Transcript.Title(Record("{\"aiTitle\":\"whole\"}", "{\"aiTitle\":\"half")) == "whole"
            );
            T(
                "use: the newest answer of the main conversation",
                () =>
                {
                    var use = Transcript.LastUse(Record(Answer(1), Answer(5), Answer(9, "\"isSidechain\":true,"), Said("user", "hi")));
                    return use.Input == 5 && use.CacheRead == 7 && use.CacheWrite == 0 && use.Output == 2 && use.Model == "m";
                }
            );
            T("use: far from the end", () => Transcript.LastUse(Record(Answer(3), filler, filler)).Input == 3);
            T("use: none", () => Transcript.LastUse(Record(filler)) == null);
            T(
                "chat: who said what, notices and side work left out",
                () =>
                    Texts(
                        Record(
                            Said("user", "hello"),
                            Said("user", "<command-name>/x</command-name>"),
                            Said("assistant", "hi 😀"),
                            "{\"type\":\"user\",\"isMeta\":true,\"message\":{\"content\":\"meta\"}}",
                            "not json with \"message\"",
                            "{\"type\":\"assistant\",\"message\":{\"content\":[{\"type\":\"tool_use\",\"name\":\"Bash\",\"input\":{\"command\":\"ls\"}}]}}",
                            "{\"type\":\"user\",\"message\":{\"content\":[{\"type\":\"tool_result\",\"content\":\"out\"}]}}"
                        )
                    ) == "user:text=hello|assistant:text=hi 😀|assistant:tool=ls|tool:result=out"
            );
            T(
                "chat: goes on where it stopped, whole lines only",
                () =>
                {
                    string file = Record(Said("user", "one"));
                    long offset = 0;
                    if (Texts(file, ref offset) != "user:text=one" || Texts(file, ref offset) != null)
                        return false;
                    string next = Said("user", "two");
                    File.AppendAllText(file, next.Substring(0, 20));
                    if (Texts(file, ref offset) != null)
                        return false;
                    File.AppendAllText(file, next.Substring(20) + "\n");
                    return Texts(file, ref offset) == "user:text=two" && offset == new FileInfo(file).Length;
                }
            );
            T(
                "chat: only the newest 30 pictures are shown",
                () =>
                {
                    var lines = Enumerable
                        .Range(0, 40)
                        .Select(i =>
                            "{\"type\":\"user\",\"message\":{\"content\":[{\"type\":\"image\",\"source\":{\"data\":\"p" + i + "\"}}]}}"
                        );
                    var parts = Texts(Record(lines.ToArray())).Split('|');
                    return parts.Length == 40 && parts[9] == "user:imgskip=" && parts[10] == "user:img=p10" && parts[39] == "user:img=p39";
                }
            );
            T(
                "memory: reading a large record 40 times allocates little",
                () =>
                {
                    string file = Record(Enumerable.Repeat(filler, 60).Append(Answer(4)).ToArray());
                    Transcript.LastUse(file);
                    Transcript.Title(file);
                    long before = GC.GetTotalAllocatedBytes(true);
                    for (int i = 0; i < 40; i++)
                    {
                        Transcript.LastUse(file);
                        Transcript.Title(file);
                    }
                    return GC.GetTotalAllocatedBytes(true) - before < 1024 * 1024;
                }
            );
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
