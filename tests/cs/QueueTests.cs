using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

// queue: which agent runs in a session, which texts are refused, and that no agent path can carry a queue ticket
static class QueueTests
{
    static UiProcTree.P P(int id, int parent, string name)
    {
        return new UiProcTree.P
        {
            Id = id,
            Parent = parent,
            Name = name,
        };
    }

    static string Agent(IDictionary<int, string> cmd, params UiProcTree.P[] all)
    {
        return QueueCore.AgentOf(10, all, id => cmd != null && cmd.TryGetValue(id, out var c) ? c : "");
    }

    public static void Run(Action<string, Func<bool>> T)
    {
        T(
            "queue: the agent's own program is named, and not when two run side by side",
            () =>
            {
                QueueCore.AgentOf(10, new[] { P(10, 1, "pwsh.exe"), P(11, 10, "claude.exe") }, id => "", out int one);
                QueueCore.AgentOf(10, new[] { P(10, 1, "pwsh.exe"), P(11, 10, "claude.exe"), P(12, 10, "claude.exe") }, id => "", out int two);
                return one == 11 && two == 0;
            }
        );
        T("queue: claude under the shell", () => Agent(null, P(10, 1, "pwsh.exe"), P(11, 10, "claude.exe")) == "claude");
        T(
            "queue: claude as a node script, behind cmd",
            () =>
                Agent(
                    new Dictionary<int, string>
                    {
                        [12] = "\"C:\\n\\node.exe\" \"C:\\x\\node_modules\\@anthropic-ai\\claude-code\\cli.js\"",
                    },
                    P(10, 1, "pwsh.exe"),
                    P(11, 10, "cmd.exe"),
                    P(12, 11, "node.exe")
                ) == "claude"
        );
        T(
            "queue: a bare shell or any other program = unknown",
            () =>
                Agent(null, P(10, 1, "pwsh.exe")) == ""
                && Agent(null, P(10, 1, "pwsh.exe"), P(11, 10, "vim.exe")) == ""
                && Agent(new Dictionary<int, string> { [11] = "node server.js" }, P(10, 1, "pwsh.exe"), P(11, 10, "node.exe")) == ""
        );
        T(
            "queue: claude in another session does not count",
            () => Agent(null, P(10, 1, "pwsh.exe"), P(20, 1, "pwsh.exe"), P(21, 20, "claude.exe")) == ""
        );
        T(
            "queue: codex and opencode by name and by script",
            () =>
                Agent(null, P(11, 10, "codex.exe")) == "codex"
                && Agent(null, P(11, 10, "opencode.exe")) == "opencode"
                && Agent(new Dictionary<int, string> { [11] = "node C:/x/node_modules/@openai/codex/bin/codex.js" }, P(11, 10, "node.exe"))
                    == "codex"
                && Agent(new Dictionary<int, string> { [11] = "node \"C:\\x\\opencode-ai\\bin\\opencode\"" }, P(11, 10, "node.exe"))
                    == "opencode"
        );
        T(
            "queue: the outer agent wins over one it started; two side by side = unknown",
            () =>
                Agent(null, P(11, 10, "claude.exe"), P(12, 11, "codex.exe")) == "claude"
                && Agent(null, P(11, 10, "claude.exe"), P(12, 10, "codex.exe")) == ""
        );
        T("queue: a process loop ends", () => Agent(null, P(11, 10, "cmd.exe"), P(10, 11, "pwsh.exe")) == "");
        T(
            "queue: an argument that only NAMES an agent is not one",
            () => Agent(new Dictionary<int, string> { [11] = "node tool.js --for claude codex.js" }, P(11, 10, "node.exe")) == ""
        );
        T(
            "queue: texts",
            () =>
                QueueCore.Problem("fix the bug\nthen run the tests") == null
                && QueueCore.Problem("வணக்கம் 😀 \"q\" $(x)") == null
                && new[] { "", "  ", null, "a\rb", "a\u001b[201~b", "a\u202eb", "a\u2066b", new string('x', 16001) }.All(x =>
                    QueueCore.Problem(x) != null
                )
        );
        T(
            "queue: Enter carries nothing the caller did not get checked again",
            () =>
            {
                var ops = new List<string>();
                var a = new JsonObject
                {
                    ["session"] = 3,
                    ["text"] = "x",
                    ["owner"] = true,
                    ["seq"] = 1,
                };
                string r = UiDrive.TypeWithEnter(
                    (op, x) =>
                    {
                        ops.Add(op + (x.ContainsKey("text") ? "+text" : ""));
                        return op == "type"
                            ? "{\"ok\":true,\"data\":{\"session\":3,\"needEnter\":true}}"
                            : UiAgentCore.Fail("refused", "refused: the session shows something else now");
                    },
                    _ => 1,
                    a,
                    _ => { }
                );
                return string.Join(",", ops) == "type+text,enter" && !r.Contains("\"ok\":true");
            }
        );
        T(
            "queue: the agent API has no queue op",
            () => new[] { "queue", "queueSend", "queueLoad", "queueSave", "queue-add" }.All(x => !UiDrive.Ops.Contains(x))
        );
    }
}
