using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;

// Project keys, window side: Settings > API keys (web/vault.js) and the question for the user (web/vault-ask.js). Rules are in
// VaultCore.cs, what an agent may do in VaultAgent.cs.
//   page -> {t:"vault", op:...}   window -> vault (the list), vaultSaved, vaultFound, vaultAnswered
// The page gets names and facts, never a value that is saved. What gives a key to an agent needs the user at the window.
partial class MainForm
{
    const int VaultMaxEnv = 256 * 1024;
    VaultStore vaultStore;
    VaultAgent vaultAgent;
    List<KeyValuePair<string, string>> vaultFound; // read from a .env file, waits for the user's choice. Window's thread only

    VaultStore Vault
    {
        get { return vaultStore ??= new VaultStore(Path.Combine(Profile.LocalDir, "keys")); }
    }

    void VaultStart(UiAgentHost h)
    {
        var agent = vaultAgent = new VaultAgent(h, Vault) { IsCli = IsOwnCli };
        h.Keys = agent.Handle;
        h.AddNote = NoteFromAgent;
        h.SetBackground = BackgroundFromAgent;
    }

    // exactly the program file that belongs to this window
    static bool IsOwnCli(int pid)
    {
        try
        {
#if MAC
            string here = MacNative.PathOf(Environment.ProcessId);
            return here != null && MacNative.PathOf(pid) == here;
#else
            string dir = AppContext.BaseDirectory.TrimEnd('\\'),
                root = Path.GetFullPath(Path.Combine(dir, "..", "..", ".."));
            using var p = System.Diagnostics.Process.GetProcessById(pid);
            string exe = Path.GetFullPath(p.MainModule.FileName);
            var own = new List<string> { Path.Combine(dir, "chilli-cli.exe") };
            if (File.Exists(Path.Combine(root, "current.txt")))
                own.Add(Path.Combine(root, "cli", "chilli-cli.exe"));
            return own.Any(x => string.Equals(Path.GetFullPath(x), exe, StringComparison.OrdinalIgnoreCase));
#endif
        }
        catch
        {
            return false;
        }
    }

    // why a click does not count, null = it does
    string VaultGate()
    {
        return remoteDebug && !TestHidden ? "This is not possible while remote debugging is on."
            : !OwnerIsHere() ? "Click the button yourself, with the Chilli window in front."
            : null;
    }

    void OnVault(JsonElement r)
    {
        if (!uiMsgFromApp)
        {
            UiAudit("keys message refused (not the app page)");
            return;
        }
        string id = Str(r, "id");
        switch (Str(r, "op"))
        {
            case "list":
                VaultList();
                break;
            case "save":
                VaultSaved(VaultGate() ?? VaultSave(r));
                break;
            case "delete":
                VaultSaved(Vault.Change(d => d.Keys.RemoveAll(k => k.Id == id) > 0) ? null : "unsaved");
                break;
            case "ungrant":
                string folder = Str(r, "folder"),
                    use = Str(r, "use");
                VaultSaved(Vault.Change(d => d.Grants.RemoveAll(g => g.Key == id && g.Folder == folder && g.Use == use) > 0) ? null : "unsaved");
                break;
            case "free":
                bool free = IsTrue(r, "on");
                string not = free ? VaultGate() : null; // turning it off is never refused
                VaultSaved(not ?? (Vault.Change(d => (d.Free = free) == free) ? null : "unsaved"));
                if (not == null)
                    UiAudit(free ? "keys are used without questions (owner)" : "keys ask again (owner)");
                break;
            case "forget":
                VaultSaved(Vault.Read() == null && Vault.Forget() ? null : "unsaved");
                break;
            case "envFile":
                VaultEnvFile();
                break;
            case "envText":
                string text = Str(r, "text");
                VaultEnv(text.Length > VaultMaxEnv ? null : text);
                break;
            case "envDrop":
                vaultFound = null;
                break;
            case "envAdd":
                VaultSaved(VaultGate() ?? VaultImport(r));
                break;
            case "test":
                _ = VaultTest(id);
                break;
            case "setupSave":
                _ = VaultSetupSave(r, id);
                break;
            case "setupClosed":
                vaultAgent?.SetupClosed(id);
                break;
            case "answer":
                string why = VaultGate() ?? vaultAgent?.Decide(id, Str(r, "decision"));
                PostLater(
                    new
                    {
                        t = "vaultAnswered",
                        id,
                        why,
                    }
                );
                VaultList();
                break;
        }
    }

    void VaultSaved(string why)
    {
        PostLater(new { t = "vaultSaved", why });
        VaultList();
    }

    void VaultList()
    {
        var d = Vault.Read();
        PostLater(
            new
            {
                t = "vault",
                broken = d == null,
                free = d?.Free == true,
                services = VaultServices.All.Select(s => new
                {
                    id = s.Id,
                    label = s.Label,
                    name = s.Name,
                    url = s.Url,
                    example = s.Example,
                    where = s.Where,
                    header = s.Header,
                    login = s.Login,
                }),
                keys = d?.Keys.OrderBy(k => k.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(k => new
                    {
                        id = k.Id,
                        name = k.Name,
                        service = VaultServices.Get(k.Kind).Id,
                        state = k.State,
                        user = k.User,
                        test = k.Test,
                        url = k.Url,
                        header = k.Header,
                        folder = k.Folder,
                        run = k.Run,
                        grants = d.Grants.Where(g => g.Key == k.Id).Select(g => new { folder = g.Folder, use = g.Use }),
                    }),
            }
        );
    }

    string VaultSave(JsonElement r)
    {
        string problem = null,
            id = Str(r, "id");
        var key = new VaultKey
        {
            Id = id.Length > 0 ? id : null,
            Name = Str(r, "name").Trim(),
            Value = Str(r, "value").Trim(),
            Url = Str(r, "url").Trim(),
            Header = Str(r, "header").Trim(),
            User = Str(r, "user").Trim(),
            Folder = Str(r, "folder").Trim(),
            Run = IsTrue(r, "run"),
        };
        key.SetKind(Str(r, "service"));
        bool saved = Vault.Change(d => (problem = VaultCore.Put(d, key)) == null);
        UiAudit("keys " + (saved ? "saved (owner)" : "not saved"));
        if (saved)
            _ = VaultTest(key.Id);
        return saved ? null : problem ?? "unsaved";
    }

    // one request that only reads, to the key's own address
    async Task VaultTest(string id)
    {
        if (vaultAgent == null)
            return;
        string state = await vaultAgent.Check(id);
        PostLater(
            new
            {
                t = "vaultTested",
                id,
                state,
            }
        );
        VaultList();
    }

    // The box for keys that an agent prepared (web/vault-setup.js)
    async Task VaultSetupSave(JsonElement r, string id)
    {
        var typed = new List<VaultAgent.Typed>();
        if (r.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
            foreach (var x in items.EnumerateArray().Take(VaultAgent.MaxSetup))
                typed.Add(
                    new VaultAgent.Typed
                    {
                        Value = Str(x, "value"),
                        Url = Str(x, "url"),
                        User = Str(x, "user"),
                        Run = IsTrue(x, "run"),
                        All = IsTrue(x, "all"),
                    }
                );
        int at = 0;
        string why = VaultGate() ?? (vaultAgent == null ? "gone" : vaultAgent.SetupSave(id, typed, out at));
        PostLater(
            new
            {
                t = "vaultSetup",
                id,
                why,
                at,
            }
        );
        if (why != null)
            return;
        VaultList();
        var states = await vaultAgent.SetupTest(id);
        PostLater(
            new
            {
                t = "vaultSetup",
                id,
                states,
            }
        );
        VaultList();
    }

    void VaultEnvFile()
    {
        string path;
        using (var dialog = new OpenFileDialog { Title = "Choose a .env file", CheckFileExists = true })
        {
            if (AskDialog(dialog) != DialogResult.OK)
                return;
            path = dialog.FileName;
        }
        string text = null;
        try
        {
            if (SafePath.IsLocalDrivePath(path) && new FileInfo(path).Length <= VaultMaxEnv)
                text = File.ReadAllText(path);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        VaultEnv(text);
    }

    // The page chooses by name; the values wait here
    void VaultEnv(string text)
    {
        vaultFound = text == null ? null : VaultCore.Env(text);
        PostLater(
            new
            {
                t = "vaultFound",
                ok = text != null,
                names = vaultFound?.Select(x => x.Key),
                urls = vaultFound?.Select(x => VaultCore.FromEnv(x.Key, x.Value, "").Url),
            }
        );
    }

    string VaultImport(JsonElement r)
    {
        var names = Strings(r, "names");
        string folder = Str(r, "folder").Trim(),
            problem = null;
        var found = vaultFound?.Where(x => names.Contains(x.Key)).ToList();
        if (found == null || found.Count == 0)
            return "none";
        bool saved = Vault.Change(d =>
        {
            foreach (var x in found)
            {
                var old = d.Keys.FirstOrDefault(k => string.Equals(k.Name, x.Key, Os.Names) && string.Equals(k.Folder, folder, Os.Names));
                var k = old?.With(x.Value) ?? VaultCore.FromEnv(x.Key, x.Value, folder);
                problem = VaultCore.Put(d, k);
                if (problem != null)
                    return false;
            }
            return true;
        });
        if (saved)
            vaultFound = null;
        return saved ? null : problem ?? "unsaved";
    }

}
