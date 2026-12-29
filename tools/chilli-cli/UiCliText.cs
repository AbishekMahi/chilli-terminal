using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;

// chilli-cli ui ... without --json: the window's answer as text to read. Every text of the window goes through Clean.
static partial class UiCli
{
    const int MaxDepth = 40;

    public static string Human(string sub, JsonElement d)
    {
        var o = new StringBuilder();
        switch (sub)
        {
            case "enabled":
                o.Append("Let an agent control the window: ")
                    .Append(B(d, "enabled") ? "on" : "off")
                    .Append("  (")
                    .Append(Clean(S(d, "app"), 40))
                    .Append(' ')
                    .Append(Clean(S(d, "appVersion"), 40))
                    .Append(", protocol ")
                    .Append(N(d, "version"))
                    .Append(')');
                break;
            case "state":
                State(o, d);
                break;
            case "suggest-launcher":
            case "suggest-watcher":
                o.Append("Shown to the user, waiting for their decision.\n")
                    .Append("Nothing is added or started unless they confirm it in the window; do not send it again.");
                break;
            case "background":
                o.Append("The picture is the background now. To go back: chilli-cli ui action pictureBack");
                break;
            case "note":
                o.Append("The note is saved in the user's quick notes.");
                break;
            case "split":
                o.Append(N(d, "newSession"));
                break;
            case "settings":
                foreach (var s in Arr(d, "settings"))
                {
                    var op = new List<string>();
                    foreach (var x in Arr(s, "options"))
                        op.Add(Clean(x.ToString(), 40));
                    o.Append(Clean(S(s, "key") ?? "", 60).PadRight(26))
                        .Append(Clean(s.TryGetProperty("value", out var sv) ? sv.ToString() : "", 60).PadRight(16))
                        .Append(Clean(S(s, "name") ?? "", 80))
                        .Append(
                            op.Count > 0 ? "  [" + string.Join(", ", op) + "]"
                            : N(s, "min") != "-" ? "  [" + N(s, "min") + " to " + N(s, "max") + "]"
                            : ""
                        )
                        .Append("  by hand: " + Clean(S(s, "where") ?? "", 120))
                        .Append('\n');
                }
                o.Append(
                    "\nOnly the user changes these. Tell them the steps, or open the page (not for the phone): chilli-cli ui action settings KEY\n"
                );
                foreach (var x in Arr(d, "ownerOnly"))
                    o.Append(Clean(S(x, "key") ?? "", 60).PadRight(26)).Append(Clean(S(x, "where") ?? "", 120)).Append('\n');
                break;
            case "actions":
                foreach (var x in Arr(d, "actions"))
                    o.Append(Clean(S(x, "name") ?? "", 40).PadRight(16)).Append(Clean(S(x, "text") ?? "", 300)).Append('\n');
                break;
            case "set":
                o.Append(Clean(S(d, "key") ?? "", 60))
                    .Append(" = ")
                    .Append(Clean(d.TryGetProperty("value", out var nv) ? nv.ToString() : "", 60));
                break;
            case "action":
            {
                var op = new List<string>();
                foreach (var x in Arr(d, "open"))
                    op.Add(Clean(x.ToString(), 60));
                o.Append("ok").Append(op.Count > 0 ? "; open now: " + string.Join(", ", op) : "");
                break;
            }
            case "processes":
                Processes(o, d);
                break;
            case "screenshot":
                o.Append(Clean(S(d, "path"), 1024)).Append("  ").Append(N(d, "width")).Append('x').Append(N(d, "height"));
                break;
            case "manage-status":
                Manage(o, d);
                break;
            case "watch":
                o.Append("cursor ")
                    .Append(N(d, "cursor"))
                    .Append(B(d, "timedOut") ? " (no change)" : "")
                    .Append(B(d, "gap") ? " (GAP: older events were dropped, check manage-status)" : "")
                    .Append("  watcher ")
                    .Append(Clean(S(d, "watcher") ?? "?", 20))
                    .Append('\n');
                foreach (var e in Arr(d, "events"))
                    o.Append("  ")
                        .Append(N(e, "seq"))
                        .Append("  session ")
                        .Append(N(e, "session"))
                        .Append("  ")
                        .Append(Clean(S(e, "kind") ?? "?", 30))
                        .Append('\n');
                break;
            case "watcher-info":
            {
                var w = d.ValueKind == JsonValueKind.Object && d.TryGetProperty("watcher", out var wv) ? wv : default;
                o.Append("watcher ")
                    .Append(Clean(S(w, "name") ?? "?", 60))
                    .Append("  ")
                    .Append(Clean(S(w, "state") ?? "?", 20))
                    .Append("  autonomy ")
                    .Append(Clean(S(w, "autonomy") ?? "?", 20))
                    .Append(B(w, "dryRun") ? "  DRY RUN" : "")
                    .Append("  actions ")
                    .Append(N(w, "ops"))
                    .Append('/')
                    .Append(N(w, "maxOps"))
                    .Append("  minutes left ")
                    .Append(N(w, "minutesLeft"))
                    .Append("  cursor ")
                    .Append(N(d, "cursor"));
                break;
            }
            case "tasks":
            case "task-set":
                foreach (var t in Arr(d, "tasks"))
                {
                    o.Append(N(t, "id"))
                        .Append("  [")
                        .Append(Clean(S(t, "status") ?? "?", 10))
                        .Append("]  ")
                        .Append(Clean(S(t, "title") ?? "", 300));
                    if (!string.IsNullOrEmpty(S(t, "doneWhen")))
                        o.Append("  | done when: ").Append(Clean(S(t, "doneWhen"), 500));
                    if (!string.IsNullOrEmpty(S(t, "note")))
                        o.Append("  | note: ").Append(Clean(S(t, "note"), 2000));
                    o.Append('\n');
                }
                o.Append(N(d, "open")).Append(" open, ").Append(N(d, "needsYou")).Append(" on the user's list");
                break;
            case "task-add":
                o.Append("task ").Append(N(d, "task"));
                break;
            case "watcher-done":
                o.Append("done; summary saved: ").Append(Clean(S(d, "path") ?? "(not saved)", 400));
                break;
            case "new":
                o.Append(N(d, "newSession"));
                break;
            case "type":
                o.Append("typed ").Append(N(d, "bytes")).Append(" bytes").Append(B(d, "enter") ? " + Enter" : "");
                break;
            case "wait":
                o.Append(Clean(S(d, "state") ?? "?", 20))
                    .Append(B(d, "timedOut") ? " (timed out)" : "")
                    .Append("  quiet ")
                    .Append(N(d, "since"))
                    .Append(" ms");
                break;
            case "read":
                foreach (var l in Arr(d, "lines"))
                    o.Append(Clean(l.ValueKind == JsonValueKind.String ? l.GetString() : "", 4000)).Append('\n');
                break;
            case "prompt":
                Prompt(o, d);
                break;
            case "answer":
                o.Append("answered ").Append(Clean(S(d, "choice") ?? "?", 10)).Append(" (option ").Append(N(d, "option")).Append(')');
                break;
            default:
                o.Append("ok");
                break;
        }
        return o.ToString().TrimEnd();
    }

    static string S(JsonElement e, string k)
    {
        return e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;
    }

    static string N(JsonElement e, string k)
    {
        return e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number
            ? v.GetRawText()
            : "-";
    }

    static bool B(JsonElement e, string k)
    {
        return e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
    }

    static IEnumerable<JsonElement> Arr(JsonElement e, string k)
    {
        if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Array)
            foreach (var x in v.EnumerateArray())
                yield return x;
    }

    static string Ind(int n)
    {
        return new string(' ', 2 * n);
    }

    static void State(StringBuilder o, JsonElement d)
    {
        var w = d.ValueKind == JsonValueKind.Object && d.TryGetProperty("window", out var wv) ? wv : default;
        o.Append("Window ")
            .Append(N(w, "width"))
            .Append('x')
            .Append(N(w, "height"))
            .Append(B(w, "maximized") ? " maximized" : "")
            .Append(", theme ")
            .Append(Clean(S(w, "theme") ?? "-", 40))
            .Append(", renderer ")
            .Append(Clean(S(w, "renderer") ?? "-", 40))
            .Append(", tabs ")
            .Append(Clean(S(w, "tabStripPosition") ?? "-", 20))
            .Append('\n');
        {
            var op = new List<string>();
            foreach (var x in Arr(d, "open"))
                op.Add(Clean(x.ToString(), 60));
            if (op.Count > 0)
                o.Append("Open over the window: ").Append(string.Join(", ", op)).Append('\n');
        }
        string active = N(d, "activeTab");
        o.Append("Tabs (active ").Append(active).Append(")\n");
        foreach (var t in Arr(d, "tabs"))
        {
            var flags = new List<string> { Clean(S(t, "kind") ?? "?", 10) };
            if (!B(t, "alive"))
                flags.Add("ended");
            if (B(t, "busy"))
                flags.Add("busy");
            if (B(t, "asking"))
                flags.Add("ASKING");
            if (S(t, "doing") is string dg)
                flags.Add(Clean(dg, 40).ToLowerInvariant());
            if (S(t, "agent") is string ag)
                flags.Add("runs " + Clean(ag, 40));
            if (S(t, "title") is string ttl)
                flags.Add("about: " + Clean(ttl, 120));
            if (B(t, "pinned"))
                flags.Add("pinned");
            if (B(t, "inSplit"))
                flags.Add("view " + N(t, "viewId"));
            if (S(t, "group") is string g)
                flags.Add("group: " + Clean(g));
            o.Append(Ind(1))
                .Append(N(t, "id") == active ? "* " : "  ")
                .Append('[')
                .Append(N(t, "id"))
                .Append("] ")
                .Append(Clean(S(t, "name") ?? ""))
                .Append("  (")
                .Append(string.Join(", ", flags))
                .Append(")  ")
                .Append(Clean(S(t, "cwd") ?? "", 260))
                .Append('\n');
        }
        bool any = false;
        foreach (var g in Arr(d, "groups"))
        {
            if (!any)
            {
                o.Append("Groups\n");
                any = true;
            }
            var ids = new List<string>();
            foreach (var i in Arr(g, "tabIds"))
                ids.Add(i.ValueKind == JsonValueKind.Number ? i.GetRawText() : "?");
            o.Append(Ind(1))
                .Append(Clean(S(g, "name") ?? ""))
                .Append(B(g, "collapsed") ? " (collapsed)" : "")
                .Append(": ")
                .Append(string.Join(", ", ids))
                .Append('\n');
        }
        any = false;
        foreach (var v in Arr(d, "views"))
        {
            if (!any)
            {
                o.Append("Views\n");
                any = true;
            }
            o.Append(Ind(1))
                .Append("view ")
                .Append(N(v, "id"))
                .Append("  focused ")
                .Append(N(v, "focusedSession"))
                .Append(N(v, "zoomed") != "-" ? "  zoomed " + N(v, "zoomed") : "")
                .Append('\n');
            if (v.ValueKind == JsonValueKind.Object && v.TryGetProperty("tree", out var tree))
                Tree(o, tree, 2);
        }
        if (d.ValueKind == JsonValueKind.Object && d.TryGetProperty("panels", out var p) && p.ValueKind == JsonValueKind.Object)
        {
            o.Append("Panels\n");
            foreach (var kv in p.EnumerateObject())
            {
                var e = kv.Value;
                o.Append(Ind(1)).Append(Clean(kv.Name, 40)).Append(": ").Append(B(e, "open") ? "open" : "closed");
                if (S(e, "root") is string root)
                    o.Append("  ").Append(Clean(root, 260));
                if (S(e, "url") is string url)
                    o.Append("  ").Append(Clean(url, 260));
                o.Append('\n');
                foreach (var g in Arr(e, "projects"))
                    o.Append(Ind(2))
                        .Append("git  ")
                        .Append(Clean(S(g, "folder") ?? "?", 260))
                        .Append(
                            B(g, "allowed")
                                ? "  " + Clean(S(g, "branch") ?? "-", 200) + "  changes: " + N(g, "changes")
                                : "  not allowed yet"
                        )
                        .Append('\n');
                int i = 0;
                string act = N(e, "active");
                foreach (var vt in Arr(e, "tabs"))
                {
                    o.Append(Ind(2))
                        .Append(act == i.ToString(CultureInfo.InvariantCulture) ? "* " : "  ")
                        .Append(Clean(S(vt, "kind") ?? "?", 20))
                        .Append("  ")
                        .Append(Clean(S(vt, "name") ?? ""))
                        .Append(S(vt, "path") is string vp ? "  " + Clean(vp, 260) : "")
                        .Append('\n');
                    i++;
                }
            }
        }
    }

    static void Tree(StringBuilder o, JsonElement n, int depth)
    {
        if (depth > MaxDepth)
        {
            o.Append(Ind(depth)).Append("...\n");
            return;
        }
        if (S(n, "type") == "split")
        {
            string percent = double.TryParse(N(n, "share"), NumberStyles.Float, CultureInfo.InvariantCulture, out double share)
                ? ((int)Math.Round(share * 100)) + "%"
                : "-";
            o.Append(Ind(depth)).Append("split ").Append(Clean(S(n, "dir") ?? "?", 10)).Append(' ').Append(percent).Append('\n');
            if (n.TryGetProperty("a", out var a))
                Tree(o, a, depth + 1);
            if (n.TryGetProperty("b", out var b))
                Tree(o, b, depth + 1);
        }
        else
            o.Append(Ind(depth)).Append("pane ").Append(N(n, "session")).Append('\n');
    }

    // manage-status: one line for each session
    static void Manage(StringBuilder o, JsonElement d)
    {
        foreach (var t in Arr(d, "tabs"))
        {
            string st =
                !B(t, "alive") ? "ended"
                : B(t, "asking") ? "ASKING"
                : B(t, "busy") ? "busy"
                : "idle";
            string leaf = (S(t, "cwd") ?? "").TrimEnd('\\', '/');
            int i = leaf.LastIndexOfAny(new[] { '\\', '/' });
            if (i >= 0)
                leaf = leaf.Substring(i + 1);
            o.Append(N(t, "id"))
                .Append("  ")
                .Append(Clean(S(t, "kind") ?? "?", 10).PadRight(6))
                .Append(' ')
                .Append(st.PadRight(6))
                .Append("  ")
                .Append(Clean(leaf, 60))
                .Append("  ")
                .Append(Clean(S(t, "name") ?? ""))
                .Append('\n');
        }
    }

    static void Prompt(StringBuilder o, JsonElement d)
    {
        string k = S(d, "kind") ?? "?";
        if (k != "tool")
        {
            o.Append(
                k == "other" ? "other prompt (not a Claude tool permission question: only the user can answer it)"
                : k == "none" ? "no prompt"
                : "unknown (try again)"
            );
            return;
        }
        foreach (var l in Arr(d, "lines"))
            o.Append(Clean(l.ValueKind == JsonValueKind.String ? l.GetString() : "", 400)).Append('\n');
        o.Append("tool: ")
            .Append(Clean(S(d, "tool") ?? "", 80))
            .Append("  yes option: ")
            .Append(N(d, "yes"))
            .Append(B(d, "answered") ? "  (already answered)" : "")
            .Append('\n');
        o.Append("promptHash: ").Append(Clean(S(d, "promptHash") ?? "", 40));
    }

    // the window's shape (docs\UI-AGENT-API.txt): {"sessions":[{"session","running","process":{"pid","name","children":[...]}|null}]}
    static void Processes(StringBuilder o, JsonElement d)
    {
        var list = new List<JsonElement>(Arr(d, "sessions"));
        if (list.Count == 0)
        {
            o.Append("no sessions");
            return;
        }
        foreach (var s in list)
        {
            string sid = N(s, "session");
            if (!(s.ValueKind == JsonValueKind.Object && s.TryGetProperty("process", out var p) && p.ValueKind == JsonValueKind.Object))
            {
                o.Append("session ").Append(sid).Append("  not running\n");
                continue;
            }
            o.Append("session ")
                .Append(sid)
                .Append("  ")
                .Append(Clean(S(p, "name") ?? "?", 80))
                .Append("  pid ")
                .Append(N(p, "pid"))
                .Append('\n');
            foreach (var c in Arr(p, "children"))
                o.Append(Ind(1))
                    .Append(Clean(S(c, "name") ?? "?", 80))
                    .Append("  pid ")
                    .Append(N(c, "pid"))
                    .Append("  parent ")
                    .Append(N(c, "parentPid"))
                    .Append('\n');
        }
    }
}
