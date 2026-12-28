using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

// AgentConversations.cs and ClaudeKeep.cs: which Codex conversation a tab holds, account folders, and the one-key edit.
static class AccountTests
{
    const string A = "0199a213-81c0-7800-8aa1-bbab2a035a53",
        B = "0199b000-1111-7222-8333-444455556666";

    public static void Run(Action<string, Func<bool>> check)
    {
        void T(bool ok, string name) => check(name, () => ok);

        string top = Path.Combine(Path.GetTempPath(), "chilli-account-" + Environment.ProcessId),
            home = Path.Combine(top, "codex"),
            work = Path.Combine(top, "work"),
            day = Path.Combine(home, "sessions", "2026", "12", "28");
        Directory.CreateDirectory(day);
        Directory.CreateDirectory(work);
        try
        {
            string File_(string id, string cwd, object source, string name = null)
            {
                string f = Path.Combine(day, name ?? "rollout-2026-12-28T10-00-00-" + id + ".jsonl");
                File.WriteAllText(
                    f,
                    JsonSerializer.Serialize(new { type = "session_meta", payload = new { id, cwd, source } }) + "\n{}\n"
                );
                return AgentConversations.Real(f);
            }
            string a = File_(A, work, "cli"),
                b = File_(B, work, "cli");
            T(AgentConversations.IdOf(a, work) == A, "codex: the id of a conversation in this folder");
            T(AgentConversations.IdOf(a, top) == null, "codex: another folder is refused");
            T(AgentConversations.IdOf(a, null) == null, "codex: an unknown folder is refused");
            string sub = File_(B, work, new { subagent = "review" }, "rollout-2026-12-28T10-00-01-" + B + ".jsonl");
            T(AgentConversations.IdOf(sub, work) == null, "codex: a sub-agent is refused");
            T(AgentConversations.IdOf(File_(B, work, "exec", "rollout-2026-12-28T10-00-02-" + B + ".jsonl"), work) == null, "codex: exec is refused");
            T(AgentConversations.IdOf(File_(B, work, "cli", "rollout-2026-12-28T10-00-03-" + A + ".jsonl"), work) == null, "codex: id and file name differ");
            T(AgentConversations.IdOf(File_("x; rm -rf ~", work, "cli", "rollout-2026-12-28T10-00-04-" + A + ".jsonl"), work) == null, "codex: a bad id is refused");
            T(AgentConversations.CodexResume(A) == "codex resume " + A, "codex: resume command");
            T(
                new[] { null, "", "--last", A + " --yolo", A + "\n", "a;b" }.All(x => AgentConversations.CodexResume(x) == null),
                "codex: no command without an exact id"
            );

            var tab = new AgentConversations.Tab();
            var one = new[] { 10 };
            T(AgentConversations.Update(tab, one, new[] { a }, home, work) && tab.Id == A, "codex: the open file gives the id");
            T(!AgentConversations.Update(tab, one, new string[0], home, work) && tab.Id == A, "codex: same process, nothing open for a moment");
            T(AgentConversations.Update(tab, one, new[] { a, b }, home, work) && tab.Id == null, "codex: two conversations open, none is taken");
            AgentConversations.Update(tab, one, new[] { a }, home, work);
            T(AgentConversations.Update(tab, new[] { 11 }, new string[0], home, work) && tab.Id == null, "codex: another codex, id unknown, old one dropped");
            AgentConversations.Update(tab, one, new[] { a }, home, work);
            T(AgentConversations.Update(tab, new int[0], new string[0], home, work) && tab.Id == null, "codex: ended, the tab is a shell again");
            var back = new AgentConversations.Tab { Id = A };
            T(!AgentConversations.Update(back, new int[0], new string[0], home, work) && back.Id == A, "codex: restored, not started yet, kept");
            T(!AgentConversations.Update(back, one, new string[0], home, work) && back.Id == A, "codex: restored and running, kept");
            T(AgentConversations.Update(back, new int[0], new string[0], home, work) && back.Id == null, "codex: restored, ran and ended, dropped");
            var other = new AgentConversations.Tab();
            T(!AgentConversations.Update(other, one, new[] { a }, Path.Combine(top, "another"), work) && other.Id == null, "codex: a file of another account is refused");

            T(AgentConversations.AccountVariable("claude") == "CLAUDE_CONFIG_DIR" && AgentConversations.AccountVariable("codex") == "CODEX_HOME", "account: variables");
            T(AgentConversations.AccountVariable("shell") == null, "account: no other agent");
            string userHome = AgentConversations.Real(top);
            T(AgentConversations.AccountFolder("~/work", userHome) == Path.Combine(userHome, "work"), "account: ~ is the home folder");
            string[] bad = Os.Mac ? new[] { "work", "/net/x/y", "//server/x", "/a\"b", "" } : new[] { "work", "\\\\server\\x", "C:work", "" };
            T(bad.All(d => AgentConversations.AccountFolder(d, userHome) == null), "account: only a full local folder");
            T(AgentConversations.AccountProblem("claude", work) == null, "account: a folder that is there");
            T(AgentConversations.AccountProblem("claude", Path.Combine(top, "gone"))?.Contains("never uses another account") == true, "account: a folder that is gone");
            T(AgentConversations.AccountProblem("gemini", work) != null && AgentConversations.AccountProblem("claude", "relative") != null, "account: unknown agent or folder refused");
            T(AgentConversations.AccountLine("claude", "/a/it's $(x)", true, false) == "export CLAUDE_CONFIG_DIR='/a/it'\\''s $(x)'; ", "account: quoted for sh");
            T(AgentConversations.AccountLine("codex", "C:\\it's", false, false) == "$env:CODEX_HOME='C:\\it''s'; ", "account: quoted for PowerShell");

            string Edit(string text, int days)
            {
                var p = ClaudeKeep.Make(Encoding.UTF8.GetBytes(text), days);
                return p.Problem != null ? null : Encoding.UTF8.GetString(p.Bytes);
            }
            T(Edit("{\"a\":1,  \"cleanupPeriodDays\" : 30 ,\n\"b\":[2]}\n", 365) == "{\"a\":1,  \"cleanupPeriodDays\" : 365 ,\n\"b\":[2]}\n", "keep: only the value changes");
            T(Edit("{\r\n    \"a\": {\"cleanupPeriodDays\": 1}\r\n}", 90) == "{\r\n    \"cleanupPeriodDays\": 90,\r\n    \"a\": {\"cleanupPeriodDays\": 1}\r\n}", "keep: added at the top level, layout kept");
            T(Edit("{}", 90) == "{\n  \"cleanupPeriodDays\": 90\n}", "keep: empty object");
            T(Edit("\uFEFF{\"cleanupPeriodDays\":5}", 90) == "\uFEFF{\"cleanupPeriodDays\":90}", "keep: the mark at the start stays");
            T(
                new[]
                {
                    "",
                    "[]",
                    "{",
                    "{\"a\":1,}",
                    "// c\n{}",
                    "{} x",
                    "{\"a\":1}{}",
                    "{\"cleanupPeriodDays\":1,\"cleanupPeriodDays\":2}",
                }.All(t => Edit(t, 90) == null),
                "keep: what cannot be read is refused"
            );
            T(ClaudeKeep.Make(new byte[] { (byte)'{', (byte)'"', 0xFF, (byte)'"', (byte)':', (byte)'1', (byte)'}' }, 90).Problem != null, "keep: not UTF-8 is refused");
            T(Edit("{}", 0) == null && Edit("{}", -1) == null && Edit("{}", 1000000) == null, "keep: days out of range");

            string settings = Path.Combine(top, "claude", "settings.json");
            Directory.CreateDirectory(Path.GetDirectoryName(settings));
            File.WriteAllText(settings, "{\"model\":\"x\"}");
            var plan = ClaudeKeep.Make(ClaudeKeep.Read(settings), 365);
            T(plan.Before == "" && plan.After == "\"cleanupPeriodDays\": 365" && plan.Value == null, "keep: the change is shown");
            File.WriteAllText(settings, "{\"model\":\"y\"}");
            T(ClaudeKeep.Apply(settings, 365, plan.Stamp) != null && File.ReadAllText(settings) == "{\"model\":\"y\"}", "keep: changed in between, not written");
            plan = ClaudeKeep.Make(ClaudeKeep.Read(settings), 365);
            T(ClaudeKeep.Apply(settings, 365, plan.Stamp) == null && File.ReadAllText(settings) == "{\"cleanupPeriodDays\": 365,\"model\":\"y\"}", "keep: written");
            T(File.ReadAllText(settings + ".chilli-backup") == "{\"model\":\"y\"}" && !File.Exists(settings + ".chilli-tmp"), "keep: a backup, no leftover");
            File.WriteAllText(settings, "{ broken");
            T(ClaudeKeep.Apply(settings, 90, ClaudeKeep.Make(ClaudeKeep.Read(settings), 90).Stamp) != null && File.ReadAllText(settings) == "{ broken", "keep: a broken file is left alone");
        }
        finally
        {
            Directory.Delete(top, true);
        }
    }
}
