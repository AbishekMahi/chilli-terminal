using System;
using System.IO;

// The Codex meter: the numbers of its records, and "unknown" for what is missing or odd. The records are made up after the
// structures in openai/codex (codex-rs/protocol); none comes from a real session.
static class CodexUsageTests
{
    const string When = "2026-12-28T10:00:00.000Z";
    const long At = 1798452000;

    static string Line(string limits, string type = "token_count") =>
        "{\"timestamp\":\""
        + When
        + "\",\"type\":\"event_msg\",\"payload\":{\"type\":\""
        + type
        + "\",\"info\":null,\"rate_limits\":"
        + limits
        + "}}";

    static string Win(string used, string minutes, string reset) =>
        "{\"used_percent\":" + used + ",\"window_minutes\":" + minutes + "," + reset + "}";

    static CodexUsage.Reading One(string primary, string secondary = "null", string more = "") =>
        CodexUsage.Parse(Line("{" + more + "\"primary\":" + primary + ",\"secondary\":" + secondary + "}"));

    public static void Run(Action<string, Func<bool>> T)
    {
        T(
            "codex usage: both windows with their reset times",
            () =>
            {
                var r = One(
                    Win("12.5", "300", "\"resets_at\":" + (At + 600)),
                    Win("40", "10080", "\"resets_at\":" + (At + 90000)),
                    "\"limit_id\":\"codex\","
                );
                return r.at == At
                    && r.five.used == 12.5
                    && r.five.resets == At + 600
                    && r.week.used == 40
                    && r.week.resets == At + 90000;
            }
        );
        T(
            "codex usage: the older form counts seconds from the record",
            () => One(Win("7", "299", "\"resets_in_seconds\":120")).five.resets == At + 120
        );
        T(
            "codex usage: the window is named by its length, not by its place",
            () =>
            {
                var r = One(Win("81", "10080", "\"resets_at\":" + (At + 60)));
                return r.five == null && r.week.used == 81;
            }
        );
        T(
            "codex usage: a window of unknown length is not guessed",
            () =>
            {
                var a = One(Win("5", "null", "\"resets_at\":1"), Win("5", "1440", "\"resets_at\":1"));
                var b = One("{\"used_percent\":5}");
                return a.five == null && a.week == null && b.five == null;
            }
        );
        T(
            "codex usage: odd numbers are unknown",
            () =>
            {
                foreach (string used in new[] { "null", "\"40\"", "-1", "100000", "true" })
                    if (One(Win(used, "300", "\"resets_at\":" + (At + 1))).five.used != null)
                        return false;
                foreach (string reset in new[] { "null", "5", "\"soon\"", (At + 90L * 86400).ToString(), "9e18" })
                    if (One(Win("5", "300", "\"resets_at\":" + reset)).five.resets != null)
                        return false;
                return One(Win("5", "300", "\"resets_in_seconds\":-4")).five.resets == null;
            }
        );
        T(
            "codex usage: limits of one model, other events and broken lines are not taken",
            () =>
                One(Win("5", "300", "\"resets_at\":1"), "null", "\"limit_id\":\"codex_other\",") == null
                && CodexUsage.Parse(Line("{}", "agent_message")) == null
                && CodexUsage.Parse(Line("null")) == null
                && CodexUsage.Parse(Line("{}")[..^4]) == null
                && CodexUsage.Parse("{\"type\":\"response_item\",\"payload\":{\"text\":\"\\\"token_count\\\" \\\"rate_limits\\\"\"}}") == null
        );
        T(
            "codex usage: a broken escape in a text is a line without numbers, not an error",
            () => One(Win("5", "300", "\"resets_at\":1"), "null", "\"limit_id\":\"\\ud800\",") == null
        );
        T(
            "codex usage: a record that is a link is not read",
            () =>
            {
                string home = Directory.CreateTempSubdirectory("cx").FullName;
                try
                {
                    string day = Path.Combine(home, "sessions", "2026", "12", "28"),
                        outside = Path.Combine(home, "elsewhere.jsonl");
                    Directory.CreateDirectory(day);
                    File.WriteAllText(outside, Line("{\"primary\":" + Win("9", "300", "\"resets_at\":1") + "}") + "\n");
                    try
                    {
                        File.CreateSymbolicLink(Path.Combine(day, "rollout-link.jsonl"), outside);
                    }
                    catch (IOException)
                    {
                        return true; // Windows without the right to make links: there is none to refuse
                    }
                    return CodexUsage.Read(home) == null;
                }
                finally
                {
                    Directory.Delete(home, true);
                }
            }
        );
        T(
            "codex usage: the end of the newest record; a record without numbers is passed over",
            () =>
            {
                string home = Directory.CreateTempSubdirectory("cx").FullName;
                try
                {
                    if (CodexUsage.Read(home) != null)
                        return false;
                    string day = Path.Combine(home, "sessions", "2026", "12", "28");
                    Directory.CreateDirectory(day);
                    string Put(string name, int minutes, string text)
                    {
                        string f = Path.Combine(day, "rollout-" + name + ".jsonl");
                        File.WriteAllText(f, text);
                        File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddMinutes(minutes));
                        return f;
                    }
                    string W(int used) => Line("{\"primary\":" + Win(used.ToString(), "300", "\"resets_at\":1") + "}");
                    Put("a", -30, W(11) + "\n");
                    Put("b", -20, W(22) + "\n" + new string('x', CodexUsage.MaxTail / 2) + "\n" + W(33) + "\n{\"half");
                    Put("c", -10, "{\"type\":\"session_meta\"}\n");
                    if (CodexUsage.Read(home).five.used != 33)
                        return false;
                    // numbers that lie before the part that is read: not found there
                    Put("d", -5, W(44) + "\n" + new string('x', CodexUsage.MaxTail + 10) + "\n");
                    return CodexUsage.Read(home).five.used == 33;
                }
                finally
                {
                    Directory.Delete(home, true);
                }
            }
        );
    }
}
