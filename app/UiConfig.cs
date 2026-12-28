using System;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

// config.json, the settings: reading it (the last good copy if it is damaged), watching it, and sending it to the page.
partial class MainForm
{
    const int ConfigQuietMs = 300; // editors write a file in several steps

    static string CfgPath
    {
        get { return Path.Combine(CfgDir, "config.json"); }
    }

    JsonElement cfg;
    string cfgText = "{}";
    FileSystemWatcher cfgWatcher;
    System.Windows.Forms.Timer cfgDebounce;

    // People edit this file by hand, so comments and a comma too many are fine. Throws on anything else.
    static string NormalizeConfig(string raw)
    {
        if (raw == null)
            throw new IOException("config.json is empty or larger than 1 MB");
        var options = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
        // written out again: the comments and the extra commas must be gone for everything that reads the text afterwards
        using (var d = JsonDocument.Parse(raw, options))
            return JsonSerializer.Serialize(d.RootElement);
    }

    void UseConfig(string text)
    {
        cfgText = text;
        cfg = JsonSerializer.Deserialize<JsonElement>(text);
    }

    void LoadConfig()
    {
        try
        {
            Directory.CreateDirectory(CfgDir);
            if (!File.Exists(CfgPath))
                SafeFile.WriteAtomic(CfgPath, DefaultConfig.Text);
            string raw = SafeFile.ReadCapped(CfgPath);
            UseConfig(NormalizeConfig(raw));
            SafeFile.KeepLastGood(CfgPath, raw); // the user's own file is never written back from this copy
        }
        catch (Exception ex)
        {
            uiCfgBad = true; // the damaged file may hold an "off" for agents, so they start switched off
            string note = "";
            try
            {
                UseConfig(NormalizeConfig(SafeFile.ReadCapped(CfgPath + ".bak")));
                note = " Using the last good copy (config.json.bak) until it is fixed.";
            }
            catch
            {
                UseConfig("{}");
            }
            PostToast("config.json error: " + ex.Message + note);
        }
    }

    JsonElement? Dig(string path)
    {
        JsonElement at = cfg;
        foreach (string part in path.Split('.'))
            if (at.ValueKind != JsonValueKind.Object || !at.TryGetProperty(part, out at))
                return null;
        return at;
    }

    string CfgStr(string path, string fallback)
    {
        var v = Dig(path);
        return v?.ValueKind == JsonValueKind.String ? v.Value.GetString() : fallback;
    }

    bool CfgBool(string path, bool fallback)
    {
        var kind = Dig(path)?.ValueKind;
        return kind == JsonValueKind.True || kind != JsonValueKind.False && fallback;
    }

    void WatchConfig()
    {
        if (cfgWatcher != null)
            return; // the page was loaded again
        try
        {
            cfgWatcher = new FileSystemWatcher(CfgDir, "config.json")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
            };
            cfgDebounce = new System.Windows.Forms.Timer { Interval = ConfigQuietMs };
            cfgDebounce.Tick += (s, e) =>
            {
                cfgDebounce.Stop();
                LoadConfig();
                PostConfig();
            };
            void Restart()
            {
                OnUi(() =>
                {
                    cfgDebounce.Stop();
                    cfgDebounce.Start();
                });
            }
            cfgWatcher.Changed += (s, e) => Restart();
            cfgWatcher.Created += (s, e) => Restart();
            cfgWatcher.Renamed += (s, e) => Restart(); // editors, and Chilli itself, save by swapping in a new file
            cfgWatcher.EnableRaisingEvents = true;
        }
        catch { } // without the watcher a change counts after the next start
    }

    void PostConfig()
    {
        string build = Os.Mac ? "0,\"mac\":true" : Environment.OSVersion.Version.Build.ToString(),
            home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Post(
            "{\"t\":\"config\",\"os\":"
                + build
                + ",\"home\":"
                + JsonSerializer.Serialize(home)
                + ",\"ver\":\""
                + typeof(MainForm).Assembly.GetName().Version.ToString(3)
                + "\",\"cfg\":"
                + cfgText
                + "}"
        );
    }

    void OpenSettings()
    {
        try
        {
            LoadConfig(); // makes the file if it is not there yet
            OpenInEditor(CfgPath);
        }
        catch { }
    }

    // changes only this one value, so comments and layout of the user's file stay
    void SetGpu(bool on)
    {
        try
        {
            const string setting = "\"gpu\"\\s*:\\s*(true|false)";
            string text = File.ReadAllText(CfgPath);
            if (!Regex.IsMatch(text, setting))
            {
                PostToast("config.json has no \"engine.gpu\". Add it there: \"engine\": { \"gpu\": " + (on ? "true" : "false") + " }");
                return;
            }
            string changed = Regex.Replace(text, setting, "\"gpu\": " + (on ? "true" : "false"));
            if (changed != text)
                SafeFile.WriteAtomic(CfgPath, changed);
            PostToast("GPU rendering " + (on ? "on" : "off") + ". Close and reopen the Chilli window to apply.");
        }
        catch
        {
            PostToast("Could not change config.json");
        }
    }
}
