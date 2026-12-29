using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

// New keys that an agent prepares (chilli-cli keys setup, keys replace) and the user pastes in a box of the window
// (web/vault-setup.js). The agent chooses names and addresses, the user sees them and gives the values. The agent hears only
// that a key is there and if the service took it. Who has a key decides where it goes, so for "replace" the address is fixed.
sealed partial class VaultAgent
{
    public const int SetupsPerWindow = 5,
        MaxSetup = 5, // keys in one box
        MaxNote = 300;

    sealed class NewKey
    {
        public VaultKey Key; // without a value
        public string Note,
            Id; // the saved key: from the start for "replace", else after the first save
        public bool Replace,
            Login;
    }

    sealed class NewKeys
    {
        public string Id,
            No;
        public int Pid;
        public long Start;
        public DateTime Made;
        public List<NewKey> Items;
        public bool Saved,
            Testing,
            Closed;
    }

    // what the user typed for one key
    public sealed class Typed
    {
        public string Value,
            Url,
            User;
        public bool Run,
            All; // for every project
    }

    readonly RateLimiter setups = new RateLimiter(SetupsPerWindow, TimeSpan.FromMinutes(WindowMinutes));
    NewKeys setup; // the last box that was shown; under gate

    static bool True(JsonElement r, string name) => r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    // null = fine, else what is wrong with it
    string Prepare(JsonElement r, string folder, List<VaultKey> keys, out NewKey made)
    {
        made = null;
        if (r.ValueKind != JsonValueKind.Object)
            return Bad("a key to set up needs a name");
        string name = Text(r, "name");
        var there = keys.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        string note = TextClean.Clean(Text(r, "note"), MaxNote).Trim();
        if (True(r, "replace"))
        {
            if (there == null || there.Name != name)
                return No(Unknown);
            made = new NewKey
            {
                Key = there,
                Id = there.Id,
                Replace = true,
                Login = there.User.Length > 0,
                Note = note,
            };
            return null;
        }
        if (there != null)
            return No("there is already a key " + there.Name + " for this project. If it is old or refused: chilli-cli keys replace " + there.Name);
        string url = Text(r, "url");
        bool login = True(r, "login"),
            run = True(r, "run");
        var service = VaultServices.Guess(name, url);
        // a known service needs nothing from the agent but its name
        string header = Text(r, "header");
        if (url.Length == 0 && !run)
            url = name == service.Name ? service.Url : "";
        if (url.Length > 0 && header.Length == 0 && !login)
            (header, login) = (service.Header, service.Login);
        var k = new VaultKey
        {
            Name = name,
            Value = "x", // only for the check; the real one comes from the user
            Url = url,
            Header = header,
            User = login ? "x" : "",
            Folder = folder,
            Run = run,
            Test = Text(r, "test"),
        };
        k.SetKind(service.Id);
        string problem = VaultCore.Problem(k) ?? VaultCore.NewProblem(k);
        if (problem != null)
            return Bad(
                problem == "name" ? "the name needs letters, digits and _, and cannot be one that the system uses"
                : problem == "url" ? "the address starts with https:// or http:// and has no user name, ? or #"
                : problem == "header" ? "this header name cannot be used, or not together with --login"
                : problem == "test" ? "the test must be a path below the address that only reads"
                : problem == "use" ? "give the address of the service (--url), or --run for a key that only commands use"
                : "this key cannot be set up"
            );
        // letters of another alphabet can look like a known address
        if (url.Any(c => c <= ' ' || c > '~') || url.Length > 0 && new Uri(url).IdnHost.Contains("xn--", StringComparison.OrdinalIgnoreCase))
            return Bad("the address can have only plain letters");
        k.Value = k.User = "";
        made = new NewKey
        {
            Key = k,
            Login = login,
            Note = note,
        };
        return null;
    }

    string Setup(JsonElement r, int pid, long start, int session, string folder, VaultData data, List<VaultKey> keys)
    {
        if (!r.TryGetProperty("items", out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() is 0 or > MaxSetup)
            return Bad("setup needs 1 to " + MaxSetup + " keys");
        var items = new List<NewKey>();
        foreach (var x in list.EnumerateArray())
        {
            string why = Prepare(x, folder, keys, out var made);
            if (why != null)
                return why;
            if (items.Any(i => string.Equals(i.Key.Name, made.Key.Name, StringComparison.OrdinalIgnoreCase)))
                return Bad("the same name stands there twice");
            items.Add(made);
        }
        if (data.Keys.Count + items.Count(i => !i.Replace) > VaultCore.MaxKeys)
            return No("Chilli saves up to " + VaultCore.MaxKeys + " keys");
        var s = new NewKeys
        {
            Id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)),
            No = session + " setup",
            Pid = pid,
            Start = start,
            Made = h.Now(),
            Items = items,
        };
        lock (gate)
        {
            Tidy();
            if (refused.ContainsKey(s.No))
                return No("the owner chose Not now a few minutes ago. Ask them in your answer instead of trying again");
        }
        if (setups.Full(h.Now()))
            return UiAgentCore.Fail("rate_limited", "at most " + SetupsPerWindow + " key setups in " + WindowMinutes + " minutes");
        var question = new JsonObject
        {
            ["id"] = s.Id,
            ["use"] = "setup",
            ["names"] = new JsonArray(items.Select(i => (JsonNode)i.Key.Name).ToArray()),
            ["folder"] = folder,
            ["always"] = false,
            ["items"] = new JsonArray(items.Select(Shown).ToArray()),
        };
        if (!Show(question, session))
            return UiAgentCore.Fail("window_busy", CannotAsk);
        setups.Take(h.Now());
        lock (gate)
            setup = s;
        h.Audit("keys setup shown s=" + session);
        return UiAgentCore.Ok(new { state = "asking", ticket = s.Id });
    }

    static JsonNode Shown(NewKey i)
    {
        var service = VaultServices.Get(i.Key.Kind);
        return new JsonObject
        {
            ["name"] = i.Key.Name,
            ["service"] = service.Id,
            ["label"] = service.Id == VaultServices.Other ? "" : service.Label,
            ["where"] = service.Where,
            ["example"] = service.Example,
            ["address"] = i.Key.Url,
            ["header"] = i.Key.Header,
            ["login"] = i.Login,
            ["user"] = i.Key.User,
            ["run"] = i.Key.Run,
            ["folder"] = i.Key.Folder,
            ["test"] = i.Key.Test, // only what the agent chose
            ["note"] = i.Note,
            ["replace"] = i.Replace,
        };
    }

    // null = this is no setup of that process, so it is a ticket
    string SetupResult(string id, int pid, long start)
    {
        lock (gate)
        {
            var s = setup;
            if (s == null || s.Id != id || s.Pid != pid || s.Start != start)
                return null;
            if (s.Closed && !s.Testing)
            {
                setup = null;
                if (!s.Saved)
                    return No("the owner chose Not now");
                var saved = store.Read()?.Keys;
                return UiAgentCore.Ok(
                    new { state = "done", keys = s.Items.Select(i => new { name = i.Key.Name, check = saved?.FirstOrDefault(k => k.Id == i.Id)?.State ?? "" }) }
                );
            }
            // the box stays: they may have to create the key first
            if (!s.Testing && (h.Now() - s.Made).TotalSeconds > AskSeconds)
                return UiAgentCore.Ok(new { state = "done", waiting = true });
            return UiAgentCore.Ok(new { state = "asking", ticket = s.Id });
        }
    }

    // The user's click on Save, checked by the window. null = saved, else a code for the page; at = the key it is about
    public string SetupSave(string id, List<Typed> typed, out int at)
    {
        at = 0;
        NewKeys s;
        lock (gate)
            s = setup;
        if (s == null || s.Id != id || s.Closed || typed == null || typed.Count != s.Items.Count)
            return "gone";
        string problem = null;
        int now = 0;
        var made = new List<VaultKey>();
        bool saved = store.Change(d =>
        {
            for (now = 0; now < typed.Count; now++)
            {
                var i = s.Items[now];
                var t = typed[now];
                var k = new VaultKey
                {
                    Id = i.Id,
                    Name = i.Key.Name,
                    Value = (t.Value ?? "").Trim(),
                    Url = (t.Url ?? "").Trim(),
                    Header = i.Key.Header,
                    User = i.Login ? (t.User ?? "").Trim() : "",
                    Folder = t.All ? "" : i.Key.Folder,
                    Run = t.Run,
                    Test = i.Key.Test,
                };
                k.SetKind(i.Key.Kind);
                if (i.Login && k.User.Length == 0)
                    problem = "user";
                if (i.Replace)
                {
                    var old = d.Keys.FirstOrDefault(x => VaultCore.Same(x, i.Key));
                    if (old == null)
                        problem = "gone";
                    else if (k.Value.Length == 0 && !s.Saved)
                        problem = "value";
                    else
                        k = old.With(k.Value.Length > 0 ? k.Value : old.Value); // nothing but the value
                }
                problem ??= VaultCore.Put(d, k);
                if (problem != null)
                    return false;
                made.Add(k);
            }
            return true;
        });
        at = now;
        if (!saved)
            return problem ?? "unsaved";
        lock (gate)
        {
            for (int n = 0; n < made.Count; n++)
                s.Items[n].Id = made[n].Id;
            s.Saved = s.Testing = true;
        }
        h.Audit("keys saved (owner, from a setup) n=" + made.Count);
        return null;
    }

    // After every save: the state of each key, in the order of the box
    public async Task<string[]> SetupTest(string id)
    {
        NewKeys s;
        lock (gate)
            s = setup;
        if (s == null || s.Id != id)
            return Array.Empty<string>();
        try
        {
            return await Task.WhenAll(s.Items.Select(i => Check(i.Id))).ConfigureAwait(false);
        }
        finally
        {
            lock (gate)
                s.Testing = false;
        }
    }

    // The box is gone: with keys the agent goes on, without it hears a no
    public void SetupClosed(string id)
    {
        lock (gate)
        {
            if (setup == null || setup.Id != id || setup.Closed)
                return;
            setup.Closed = true;
            if (!setup.Saved)
                refused[setup.No] = h.Now().AddSeconds(NoSeconds);
        }
    }

    // ---- Does the service take the key? ----
    // One request that only reads, to the address saved with the key. Returns its state, null = no such key or no address
    public async Task<string> Check(string id)
    {
        var k = store.Read()?.Keys.FirstOrDefault(x => x.Id == id);
        var target = k == null ? null : VaultServices.TestOf(k);
        if (target == null)
            return null;
        VaultCall.Answer a;
        try
        {
            a = await Send(k, target, "GET", "", new VaultMask(Masked(k))).ConfigureAwait(false);
        }
        catch
        {
            a = new VaultCall.Answer { Problem = "connect" };
        }
        string state = VaultServices.State(k, a);
        // an agent chose this path: when it answers without the key too, the answer says nothing about the key
        if (state == "works" && k.Test.Length > 0)
            try
            {
                var open = await Send(k.With(""), target, "GET", "", new VaultMask(Masked(k))).ConfigureAwait(false);
                if (open.Problem == null && open.Status is >= 200 and < 300)
                    state = "answers";
            }
            catch { }
        Remember(k, state);
        return state;
    }

    void Remember(VaultKey used, string state)
    {
        if (used.State == state)
            return;
        store.Change(d =>
        {
            var now = d.Keys.FirstOrDefault(x => VaultCore.Same(x, used) && x.Value == used.Value);
            if (now == null)
                return false;
            now.State = state;
            return true;
        });
    }
}
