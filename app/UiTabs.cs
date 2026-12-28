using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

// What is remembered between starts: the open tabs (tabs.json) and the Claude session id of each tab (sids.json).
partial class MainForm
{
    static string TabsPath
    {
        get { return Path.Combine(CfgDir, "tabs.json"); }
    }
    static string SidPath
    {
        get { return Path.Combine(CfgDir, "sids.json"); }
    }
    readonly Dictionary<int, string> sids = new Dictionary<int, string>(); // under lock(sids)
    string lastTabsJson;
    bool saveFailureSaid; // one message, not one for every try

    // Becomes part of the "sessions" message, so it must be a valid JSON array: a damaged file gives its .bak copy or an empty list.
    static string SavedTabsJson()
    {
        return SafeFile.ReadValid(TabsPath, SafeFile.IsJsonArray) ?? "[]";
    }

    // The previous version of the program must be able to read this file: fields are only ever added.
    void SaveTabs(JsonElement r)
    {
        try
        {
            var tabs = new List<Dictionary<string, object>>();
            foreach (var tab in r.GetProperty("list").EnumerateArray())
            {
                int id = tab.GetProperty("id").GetInt32();
                if (!MachineIds.Is(id))
                    tabs.Add(SavedTab(id, tab));
            }
            string json = JsonSerializer.Serialize(tabs);
            if (json == lastTabsJson)
                return;
            Directory.CreateDirectory(CfgDir);
            SafeFile.WriteAtomic(TabsPath, json);
            lastTabsJson = json;
            saveFailureSaid = false;
        }
        catch (Exception ex) // the page sends the list again soon
        {
            CrashLog.Write("save tabs", ex);
            if (saveFailureSaid)
                return;
            saveFailureSaid = true;
            PostToast("Could not save your open tabs. Check that the disk is not full.");
        }
    }

    Dictionary<string, object> SavedTab(int id, JsonElement tab)
    {
        string kind = tab.GetProperty("kind").GetString(),
            cwd = tab.TryGetProperty("cwd", out var c) ? c.GetString() : "";
        var saved = new Dictionary<string, object>
        {
            ["id"] = id,
            ["kind"] = kind,
            ["cwd"] = cwd ?? "",
            ["name"] = tab.TryGetProperty("name", out var n) ? n.GetString() : "",
        };
        if (IsTrue(tab, "hard"))
            saved["hard"] = true; // the user typed this name: Claude's own title does not replace it
        LocalMark(id, tab, saved);
        string sid = SidOf(id);
        // an account folder that is away for now keeps the id for when it is back
        bool away = AccountAway(id);
        if (kind == "claude" && sid != null && (away || File.Exists(Path.Combine(ProjectDir(id, cwd), sid + ".jsonl"))))
            saved["sid"] = sid;
        TabAgentMark(id, kind, cwd, saved);
        if (tab.TryGetProperty("panes", out var panes) && PaneLayout.Clean(panes) is { } layout)
            saved["panes"] = layout;
        return saved;
    }

    string SidOf(int id)
    {
        lock (sids)
            return sids.TryGetValue(id, out string sid) ? sid : null;
    }

    void LoadSids()
    {
        try
        {
            string json = SafeFile.ReadValid(SidPath, SafeFile.IsJsonObject);
            if (json != null)
                foreach (var kv in JsonSerializer.Deserialize<Dictionary<string, string>>(json))
                    if (int.TryParse(kv.Key, out int id) && kv.Value != null)
                        sids[id] = kv.Value;
        }
        catch { } // without the ids a transcript is found by its title
    }

    void SetSid(int id, string sid)
    {
        lock (sids)
            sids[id] = sid;
        SaveSids();
    }

    // a closed tab's number is used again: the new tab must not get the old conversation
    void ForgetSid(int id)
    {
        lock (sids)
            if (!sids.Remove(id))
                return;
        SaveSids();
    }

    void SaveSids()
    {
        try
        {
            var all = new Dictionary<string, string>();
            lock (sids)
                foreach (var kv in sids)
                    all[kv.Key.ToString()] = kv.Value;
            Directory.CreateDirectory(CfgDir);
            SafeFile.WriteAtomic(SidPath, JsonSerializer.Serialize(all));
        }
        catch (Exception ex)
        {
            CrashLog.Write("save conversation ids", ex);
        }
    }
}
