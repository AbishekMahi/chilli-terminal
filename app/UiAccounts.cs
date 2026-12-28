using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

// Window side of AgentConversations.cs and ClaudeKeep.cs: the account folder of each tab, the Codex conversation of each tab
// (both kept in tabs.json, so a tab comes back as it was), and the Settings row about Claude's conversations.
partial class MainForm
{
    sealed class Account
    {
        public string Agent,
            Dir;
    }

    readonly Dictionary<int, Account> accounts = new Dictionary<int, Account>(); // under lock(accounts)
    readonly Dictionary<int, AgentConversations.Tab> codexTabs = new Dictionary<int, AgentConversations.Tab>(); // under lock(codexTabs)

    Account AccountOf(int id)
    {
        lock (accounts)
            return accounts.TryGetValue(id, out var a) ? a : null;
    }

    void LoadTabAgents()
    {
        try
        {
            using var d = JsonDocument.Parse(SavedTabsJson());
            foreach (var tab in d.RootElement.EnumerateArray())
            {
                if (!tab.TryGetProperty("id", out var v) || !v.TryGetInt32(out int id))
                    continue;
                if (Str(tab, "account").Length > 0)
                    accounts[id] = new Account { Agent = Str(tab, "accountFor"), Dir = Str(tab, "account") };
                if (AgentConversations.IsId(Str(tab, "codex")))
                    codexTabs[id] = new AgentConversations.Tab { Id = Str(tab, "codex") };
            }
        }
        catch (Exception e) when (e is JsonException || e is InvalidOperationException) { } // a damaged file: nothing is known
    }

    void ForgetTabAgent(int id)
    {
        lock (accounts)
            accounts.Remove(id);
        lock (codexTabs)
            codexTabs.Remove(id);
    }

    // False = this session is not started: its account folder cannot be used. A tab that comes back keeps the account that
    // is recorded here, whatever the page says.
    bool AccountReady(JsonElement r, int id)
    {
        if (!IsTrue(r, "restart"))
        {
            ForgetTabAgent(id);
            string typed = Str(r, "account");
            if (typed.Length > 0 && LocalFor(id) == null)
                lock (accounts)
                    accounts[id] = new Account
                    {
                        Agent = Str(r, "accountFor"),
                        Dir = AgentConversations.AccountFolder(typed, Home) ?? typed,
                    };
        }
        var account = AccountOf(id);
        string problem =
            account == null ? null
            : AgentConversations.AccountProblem(account.Agent, account.Dir)
                ?? (Os.Mac ? AgentConversations.ShellProblem(ResolveShell()) : null);
        if (problem == null)
            return true;
        Enqueue('E', id, JsonSerializer.Serialize(new { code = -1, error = problem }));
        return false;
    }

    string AccountVariables(int id, bool fish)
    {
        var a = AccountOf(id);
        return a == null ? "" : AgentConversations.AccountLine(a.Agent, a.Dir, Os.Mac, fish);
    }

    // where Claude Code keeps the records of this tab
    string ProjectsOf(int id)
    {
        var a = AccountOf(id);
        return a?.Agent == "claude" ? Path.Combine(FolderOf(a), "projects") : ProjectsRoot;
    }

    // the account folder as it may be touched: stored text that is no local folder leads nowhere, never to the usual account
    static string FolderOf(Account a) => SafePath.IsLocalDrivePath(a.Dir) ? a.Dir : Path.Combine(Profile.LocalDir, "no-account");

    bool AccountAway(int id)
    {
        var a = AccountOf(id);
        return a != null && (!SafePath.IsLocalDrivePath(a.Dir) || !Directory.Exists(a.Dir));
    }

    // the folder whose settings.json Claude Code reads for this tab
    string ClaudeFolderOf(int id)
    {
        var a = AccountOf(id);
        if (a?.Agent == "claude")
            return FolderOf(a);
        string own = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        return !string.IsNullOrEmpty(own) && SafePath.IsLocalDrivePath(own) ? own : Path.Combine(Home, ".claude");
    }

    string CodexHomeOf(int id)
    {
        var a = AccountOf(id);
        if (a?.Agent == "codex")
            return FolderOf(a);
        string own = Environment.GetEnvironmentVariable("CODEX_HOME");
        return !string.IsNullOrEmpty(own) && SafePath.IsLocalDrivePath(own) ? own : Path.Combine(Home, ".codex");
    }

    // "codex resume <id>" for a tab that comes back and had a conversation; null = start as usual
    string CodexResumeOf(JsonElement r, int id)
    {
        if (!IsTrue(r, "restart") || Str(r, "kind") != "shell" || Str(r, "cmd").Length > 0 || Str(r, "typed").Length > 0)
            return null;
        lock (codexTabs)
            return codexTabs.TryGetValue(id, out var tab) ? AgentConversations.CodexResume(tab.Id) : null;
    }

    // called with the running processes while the page asks which agents run (FindAgents). True = the saved tabs change.
    bool FindCodex(List<MemInfo.P> all)
    {
        bool changed = false;
        foreach (var session in sessPid)
        {
            int id = session.Key;
            if (localIds.Contains(id) || AccountAway(id) || !all.Exists(p => p.Id == session.Value))
                continue; // a shell that is gone says nothing about what ran in it
            var tree = new HashSet<int>(MemInfo.Tree(session.Value, all));
            var codex = all.Where(p => tree.Contains(p.Id) && AgentConversations.IsCodex(p.Name)).Select(p => p.Id).ToList();
            AgentConversations.Tab tab;
            lock (codexTabs)
            {
                if (!codexTabs.TryGetValue(id, out tab))
                {
                    if (codex.Count == 0)
                        continue;
                    codexTabs[id] = tab = new AgentConversations.Tab();
                }
            }
            try
            {
                string home = CodexHomeOf(id);
                var held = OpenFiles.Held(codex, Path.Combine(home, "sessions"));
                lock (codexTabs)
                    changed |= AgentConversations.Update(tab, codex, held, home, CwdOf(id, uiSess.StartOf(id)));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { } // asked again soon
        }
        return changed;
    }

    // the folder the page last reported for this tab
    readonly Dictionary<int, string> tabCwds = new Dictionary<int, string>(); // under lock(codexTabs)

    string CwdOf(int id, string otherwise)
    {
        lock (codexTabs)
            return tabCwds.TryGetValue(id, out var cwd) && cwd.Length > 0 ? cwd : otherwise;
    }

    // what tabs.json keeps about the account and the Codex conversation of a tab
    void TabAgentMark(int id, string kind, string cwd, Dictionary<string, object> saved)
    {
        var account = AccountOf(id);
        bool away = AccountAway(id);
        if (account != null)
        {
            saved["account"] = account.Dir;
            saved["accountFor"] = account.Agent;
        }
        lock (codexTabs)
        {
            tabCwds[id] = cwd ?? "";
            if (kind == "shell" && codexTabs.TryGetValue(id, out var tab) && AgentConversations.Keeps(tab, away))
                saved["codex"] = tab.Id;
        }
    }

    // ---------------- Settings: how long Claude Code keeps conversations ----------------
    static string ClaudeSettingsFile => Path.Combine(Home, ".claude", "settings.json");

    void OnClaudeKeep(JsonElement r)
    {
        string op = Str(r, "op"),
            stamp = Str(r, "stamp");
        int days = Int(r, "days", ClaudeKeep.Default);
        Task.Run(() =>
        {
            string problem = op == "apply" ? ClaudeKeep.Apply(ClaudeSettingsFile, days, stamp) : null;
            var plan = ClaudeKeep.For(ClaudeSettingsFile, days);
            PostLater(
                new
                {
                    t = "claudeKeep",
                    op,
                    days,
                    problem = problem ?? plan.Problem,
                    value = plan.Value,
                    before = plan.Before,
                    after = plan.After,
                    stamp = plan.Stamp,
                    file = ClaudeSettingsFile,
                }
            );
        });
    }
}
