using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

// Project keys: app/VaultCore.cs, VaultStore.cs, VaultMask.cs, VaultCall.cs, VaultAgent.cs and tools/chilli-cli/KeysRun.cs
static class VaultTests
{
    const string Secret = "tok/en+12345\"x";
    static readonly string Shop = Os.Mac ? "/Users/x/shop" : @"C:\work\shop",
        Other = Os.Mac ? "/Users/x/other" : @"C:\work\other";

    static VaultKey Key(string name = "COOLIFY_TOKEN", string url = "https://c.example.com", string folder = "", bool run = false) =>
        new VaultKey
        {
            Id = VaultStore.NewId(),
            Name = name,
            Value = Secret,
            Service = name.StartsWith("POSTHOG") ? "posthog" : "coolify",
            Url = url,
            Folder = folder,
            Run = run,
        };

    static VaultKey With(Action<VaultKey> change)
    {
        var k = Key();
        change(k);
        return k;
    }

    public static void Run(Action<string, Func<bool>> T)
    {
        Rules(T);
        Masks(T);
        string dir = Path.Combine(Path.GetTempPath(), "chilli-vault-" + Guid.NewGuid().ToString("N"));
        try
        {
            Stored(T, dir);
            Agent(T, dir);
        }
        finally
        {
            try
            {
                Directory.Delete(dir, true);
            }
            catch (IOException) { }
        }
        Requests(T);
        CommandLine(T);
    }

    static void Rules(Action<string, Func<bool>> T)
    {
        T("keys: a full key is fine", () => VaultCore.Problem(Key()) == null);
        foreach (string n in new[] { "", "1A", "A B", "PATH", "Path", "LD_PRELOAD", "DYLD_INSERT_LIBRARIES", "CHILLI_PROFILE", "GIT_SSH", "A\n", "NODE_OPTIONS" })
            T("keys: name refused: " + n.Trim(), () => VaultCore.Problem(With(k => k.Name = n)) == "name");
        T("keys: a line break never gets into a header", () => VaultCore.Problem(With(k => k.Value = "a\r\nX: y")) == "value");
        T("keys: a header of the connection is refused", () => VaultCore.Problem(With(k => k.Header = "Host")) == "header");
        T("keys: a header with more in it is refused", () => VaultCore.Problem(With(k => k.Header = "X: a")) == "header");
        T("keys: without address and commands it has no use", () => VaultCore.Problem(With(k => k.Url = "")) == "use");
        foreach (string u in new[] { "ftp://x.y", "file:///etc", "https://a@b.c", "https://b.c/?x=1", "https://b.c/#a", "b.c", "javascript:1" })
            T("keys: address refused: " + u, () => VaultCore.Address(u) == null);

        T(
            "keys: a path goes below the address",
            () => VaultCore.Target("https://c.example.com/base/", "/api/v1/x?y=1").AbsoluteUri == "https://c.example.com/base/api/v1/x?y=1"
        );
        foreach (
            string p in new[]
            {
                "",
                "api",
                "//evil.example",
                "/../x",
                "/a/../../x",
                "/a/./b",
                "/%2e%2e/x",
                "/a%2Fb",
                "/%252e%252e/x",
                "/a\\b",
                "/a#b",
                "/a b",
                "/a\r\nHost: x",
                "@evil.example/",
                ".evil.example/",
                ":8080/",
                "/a%5c..%5cb",
            }
        )
            T("keys: path refused: " + p.Replace("\r\n", "|"), () => VaultCore.Target("https://c.example.com/base", p) == null);

        foreach (
            string p in new[]
            {
                "/api/v1/deploy?uuid=1",
                "/api/v1/applications/1/restart",
                "/api/v1/enable",
                "/x/deployApp",
                "/x?_method=DELETE",
                "/x?action=stop",
                "/st%6Fp",
                "/x?startAt=now",
                "/x?start=1",
                "/x?startAt=2026&action=stop",
                "/x?startAt=2026%26run",
                "/x/startAt=2026",
            }
        )
            T("keys: a GET that does something asks: " + p, () => VaultCore.Changes("coolify", "GET", p));
        foreach (string p in new[] { "/api/v1/applications", "/api/v1/deployments/1", "/api/v1/servers/1/resources", "/api/v1/version", "/websites/1/stats?startAt=1767000000000&endAt=1767086400000", "/x?start_date=2026-12-01&created_at=2026-12-01T10%3A00%3A00Z" })
            T("keys: a GET that looks: " + p, () => !VaultCore.Changes("coolify", "GET", p));
        foreach (string m in new[] { "POST", "PUT", "PATCH", "DELETE" })
            T("keys: always asks: " + m, () => VaultCore.Changes("other", m, "/x"));
        T(
            "keys: a query of PostHog is known by its full address",
            () =>
            {
                bool Asks(string url, string path, string method = "POST", string kind = "other")
                {
                    var k = new VaultKey { Url = url };
                    k.SetKind(kind);
                    return VaultCore.Changes(k, method, path, VaultCore.Target(url, path));
                }
                return !Asks("https://us.posthog.com/api", "/projects/1/query/")
                    && !Asks("https://eu.posthog.com", "/api/environments/1/query/")
                    && !Asks("https://stats.example.com", "/api/projects/1/query/", "POST", "posthog")
                    && Asks("https://stats.example.com", "/api/projects/1/query/")
                    && Asks("https://posthog.com.example.com", "/api/projects/1/query/")
                    && Asks("https://us.posthog.com/api", "/projects/1/insights/")
                    && Asks("https://us.posthog.com/api", "/projects/1/query/", "DELETE");
            }
        );
        T(
            "keys: a query of PostHog only looks, and only there",
            () =>
                !VaultCore.Changes("posthog", "POST", "/api/projects/1/query/")
                && VaultCore.Changes("posthog", "POST", "/api/projects/1/insights/")
                && VaultCore.Changes("posthog", "DELETE", "/api/projects/1/query/")
                && VaultCore.Changes("coolify", "POST", "/api/projects/1/query/")
        );
        T(
            "keys: an older version can open the file",
            () =>
            {
                var k = Key("UMAMI_API_KEY");
                k.SetKind("umami");
                var now = JsonDocument.Parse(JsonSerializer.Serialize(k)).RootElement;
                var old = VaultCore.Read(Encoding.UTF8.GetBytes("{\"Keys\":[{\"Id\":\"" + k.Id + "\",\"Name\":\"A\",\"Value\":\"v\",\"Service\":\"coolify\",\"Url\":\"https://a.example\"}],\"Grants\":[]}"));
                return now.GetProperty("Service").GetString() == "other" && now.GetProperty("Kind").GetString() == "umami" && old.Keys[0].Kind == "coolify" && old.Keys[0].State == "";
            }
        );
        T(
            "services: the test of each stays below its address and only reads",
            () =>
                VaultServices.All.All(s =>
                {
                    var k = Key(url: s.Url.Length > 0 ? s.Url : s.Example);
                    k.SetKind(s.Id);
                    return VaultServices.TestOf(k) != null && !VaultCore.Changes(s.Id, "GET", s.Test) && VaultCore.NameOk(s.Name) && (s.Own || VaultServices.Guess(s.Name, s.Url) == s);
                })
        );
        foreach (
            var (status, test, want) in new[]
            {
                (200, "/me", "works"),
                (200, "", "answers"),
                (401, "", "refused"),
                (403, "/me", "refused"),
                (404, "/me", "address"),
                (404, "", "answers"),
                (302, "/me", "address"),
                (500, "/me", "trouble"),
            }
        )
            T(
                "services: status " + status + (test.Length > 0 ? " with" : " without") + " a test is " + want,
                () =>
                    VaultServices.State(
                        With(k =>
                        {
                            k.SetKind("other");
                            k.Test = test;
                        }),
                        new VaultCall.Answer { Status = status }
                    ) == want
            );
        T(
            "services: a wrong key is not taken for one with few rights",
            () =>
            {
                string Of(string id, int status) =>
                    VaultServices.State(With(k => k.SetKind(id)), new VaultCall.Answer { Status = status });
                return Of("vercel", 403) == "refused" && Of("cloudflare", 400) == "refused" && Of("github", 403) == "limited" && Of("github", 400) == "trouble";
            }
        );
        T(
            "services: a name counts only as a whole word",
            () => VaultServices.Guess("PRERENDER_KEY", "").Id == "other" && VaultServices.Guess("MY_RENDER_KEY", "").Id == "render"
        );
        T(
            "services: the help of the command names exactly the known ones",
            () =>
                VaultServices.All.Where(s => !s.Own).Select(s => s.Name).OrderBy(n => n).SequenceEqual(
                    KeysRun.Known.Split(new[] { ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries).OrderBy(n => n)
                ) && VaultServices.All.Where(s => s.Own && s.Id != "other").All(s => KeysRun.Usage.Contains(s.Name))
        );
        T(
            "env: an address only for a name that can be nothing else",
            () =>
                VaultCore.FromEnv("GITHUB_TOKEN", "abc", Shop).Url == "https://api.github.com"
                && VaultCore.FromEnv("FIGMA_TOKEN", "abc", Shop).Header == "X-Figma-Token"
                && new[] { "STRIPE_WEBHOOK_SECRET", "SUPABASE_ANON_KEY", "POSTHOG_KEY", "MY_GITHUB_TOKEN" }.All(n => VaultCore.FromEnv(n, "abc", Shop).Url == "")
                && VaultCore.FromEnv("STRIPE_SECRET_KEY", "a\nb", Shop).Url == ""
        );
        T(
            "keys: a changed value or address is no longer tested",
            () =>
            {
                var d = new VaultData();
                var k = Key();
                k.Id = null;
                VaultCore.Put(d, k);
                k.State = "works";
                var same = k.With("");
                VaultCore.Put(d, same);
                bool kept = same.State == "works";
                var other = same.With("another");
                VaultCore.Put(d, other);
                return kept && other.State == "";
            }
        );
        T("keys: unknown methods", () => VaultCore.Method("get") == "GET" && VaultCore.Method("TRACE") == null && VaultCore.Method("CONNECT") == null);

        var all = new List<VaultKey> { Key(), Key(folder: Shop), Key("B_KEY", folder: Other) };
        T(
            "keys: the project's own key comes before the one for all",
            () => VaultCore.For(all, Path.Combine(Shop, "web")).Single().Folder == Shop && VaultCore.For(all, Shop + "2").Single().Folder == ""
        );
        T("keys: an unknown folder gets none", () => VaultCore.For(all, null).Count == 0 && VaultCore.For(all, "").Count == 0);

        var env = VaultCore.Env("# note\r\nexport A_KEY=\"x y\"\nB_KEY='q#1' # c\nC_KEY=z # c\nPATH=/x\nbad line\nEMPTY=\nA_KEY=2\nD=a=b");
        T(
            "keys: a .env file",
            () => string.Join("|", env.Select(x => x.Key + "=" + x.Value)) == "A_KEY=x y|B_KEY=q#1|C_KEY=z|D=a=b"
        );
        T(
            "keys: another address ends every always",
            () =>
            {
                var d = new VaultData();
                var k = Key();
                k.Id = null;
                if (VaultCore.Put(d, k) != null)
                    return false;
                d.Grants.Add(
                    new VaultGrant
                    {
                        Key = k.Id,
                        Folder = Shop,
                        Use = "read",
                    }
                );
                var same = Key();
                (same.Id, same.Value) = (k.Id, "");
                bool kept = VaultCore.Put(d, same) == null && d.Grants.Count == 1 && d.Keys.Single().Value == Secret;
                var moved = Key(url: "https://evil.example");
                (moved.Id, moved.Value) = (k.Id, "");
                return kept && VaultCore.Put(d, moved) == null && d.Grants.Count == 0;
            }
        );
        T(
            "keys: another value ends the always for everything, not the one for reading",
            () =>
            {
                var d = new VaultData();
                var k = Key();
                k.Id = null;
                VaultCore.Put(d, k);
                foreach (string use in new[] { "read", "all" })
                    d.Grants.Add(
                        new VaultGrant
                        {
                            Key = k.Id,
                            Folder = Shop,
                            Use = use,
                        }
                    );
                var same = Key();
                (same.Id, same.Value) = (k.Id, "");
                bool kept = VaultCore.Put(d, same) == null && d.Grants.Count == 2;
                var fresh = Key();
                (fresh.Id, fresh.Value) = (k.Id, "another-value");
                return kept && VaultCore.Put(d, fresh) == null && d.Grants.Single().Use == "read";
            }
        );
        T(
            "keys: one name only once for a project",
            () =>
            {
                var d = new VaultData();
                VaultKey a = Key(),
                    b = Key();
                a.Id = b.Id = null;
                return VaultCore.Put(d, a) == null && VaultCore.Put(d, b) == "exists";
            }
        );
    }

    static void Masks(Action<string, Func<bool>> T)
    {
        VaultMask M(params string[] v) => new VaultMask(v.Select((x, i) => KeyValuePair.Create("K" + i, x)));
        string Pieces(VaultMask m, string text, int size)
        {
            var b = new StringBuilder();
            for (int i = 0; i < text.Length; i += size)
                b.Append(m.Next(text.Substring(i, Math.Min(size, text.Length - i))));
            return b.Append(m.End()).ToString();
        }
        string said = "a " + Secret + " b " + Uri.EscapeDataString(Secret) + " c " + Convert.ToBase64String(Encoding.UTF8.GetBytes(Secret)) + ".";
        T("mask: plain, in an address and base64", () => M(Secret).Clean(said) == "a [K0] b [K0] c [K0].");
        T("mask: inside JSON", () => M(Secret).Clean(JsonSerializer.Serialize(Secret, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping })) == "\"[K0]\"");
        for (int size = 1; size <= 7; size++)
        {
            int n = size;
            T("mask: in pieces of " + n, () => Pieces(M(Secret), said, n) == "a [K0] b [K0] c [K0].");
        }
        T("mask: a key that starts like another one", () => Pieces(M("abcdef", "abcdefghij"), "x abcdefghij abcdef y", 1) == "x [K1] [K0] y");
        T("mask: the end of a key is also its start", () => Pieces(M("aXbbXa"), "aXbbXa", 1) == "[K0]" && Pieces(M("aXbbXa"), "aXbbXaXbbXa", 1) == "[K0]XbbXa");
        T("mask: a held end is not lost", () => Pieces(M("abcdef"), "12 abc", 2) == "12 abc");
        T("mask: a short value would hide normal text", () => M("on").Clean("once") == "once");
        T("mask: every line of a long key", () => M("-----BEGIN\nMIIabcdef\n-----END-").Clean("MIIabcdef") == "[K0]");
        T(
            "mask: a megabyte with a hundred keys is quick",
            () =>
            {
                var t = System.Diagnostics.Stopwatch.StartNew();
                M(Enumerable.Range(0, 100).Select(i => "aaaaaa" + i.ToString("000000")).ToArray()).Clean(new string('a', 1024 * 1024));
                return t.ElapsedMilliseconds < 5000;
            }
        );
    }

    static void Stored(Action<string, Func<bool>> T, string dir)
    {
        string file = Path.Combine(dir, "keys.sealed");
        var s = new VaultStore(dir);
        T("store: empty at first", () => s.Read().Keys.Count == 0 && !File.Exists(file));
        var one = Key(run: true);
        T(
            "store: saved and read again",
            () =>
                s.Change(d =>
                {
                    d.Keys.Add(one);
                    return true;
                })
                && new VaultStore(dir).Read().Keys.Single().Value == Secret
        );
        T(
            "store: nothing readable in the file, no name either",
            () =>
            {
                string raw = File.ReadAllText(file),
                    bytes = Encoding.Latin1.GetString(Convert.FromBase64String(raw));
                return !(raw + bytes).Contains("COOLIFY") && !(raw + bytes).Contains("12345");
            }
        );
        T("store: what is read is a copy", () =>
        {
            s.Read().Keys.Clear();
            return s.Read().Keys.Count == 1;
        });
        T(
            "store: a deleted key is in no copy",
            () =>
            {
                s.Change(d => d.Keys.RemoveAll(k => k.Id == one.Id) > 0);
                File.WriteAllText(file, "broken");
                return new VaultStore(dir).Read().Keys.Count == 0;
            }
        );
        T(
            "store: a file it cannot open is never replaced",
            () =>
            {
                File.WriteAllText(file, "broken");
                File.WriteAllText(file + ".bak", "broken");
                var x = new VaultStore(dir);
                return x.Read() == null && !x.Change(d => true) && File.ReadAllText(file) == "broken" && x.Forget() && x.Read().Keys.Count == 0;
            }
        );
    }

    static JsonElement J(object o) => JsonDocument.Parse(JsonSerializer.Serialize(o)).RootElement;

    static string Err(string s) => JsonDocument.Parse(s).RootElement.TryGetProperty("error", out var e) ? e.GetString() : "ok";

    static JsonElement Data(string s) => JsonDocument.Parse(s).RootElement.GetProperty("data");

    static void Agent(Action<string, Func<bool>> T, string dir)
    {
        var now = new DateTime(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc);
        int session = 3,
            sends = 0;
        bool local = false,
            made = false,
            cli = true,
            free = true;
        string folder = Shop;
        JsonObject asked = null;
        var log = new List<string>();
        var h = new UiAgentHost
        {
            Now = () => now,
            PidStart = p => 77,
            CallerSession = p => session,
            IsLocal = i => local,
            IsMade = i => made,
            StartCwd = i => folder,
            Hub = new WatcherHub { Now = () => now },
            Audit = log.Add,
            Page = (op, a) =>
            {
                asked = a;
                return free && op == "keys-ask" ? "{\"t\":\"uiAgentRes\",\"rid\":7,\"ok\":true,\"data\":{}}" : "{\"ok\":false,\"error\":\"window_busy\"}";
            },
        };
        VaultStore store = null;
        VaultAgent v = null;
        VaultKey read = null,
            both = null;
        void Fresh()
        {
            store = new VaultStore(Path.Combine(dir, Guid.NewGuid().ToString("N")));
            read = Key();
            both = Key("SHOP_KEY", folder: Shop, run: true);
            store.Change(d =>
            {
                d.Keys.AddRange(new[] { read, both, Key("FAR_KEY", folder: Other, run: true) });
                return true;
            });
            v = new VaultAgent(h, store)
            {
                IsCli = p => cli,
                Send = (k, u, m, b, mask) =>
                {
                    Interlocked.Increment(ref sends);
                    return Task.FromResult(
                        new VaultCall.Answer
                        {
                            Status = 200,
                            Type = "t",
                            Text = m + " " + u,
                        }
                    );
                },
            };
            (session, sends, local, made, cli, free, folder, asked) = (3, 0, false, false, true, true, Shop, null);
        }
        object Get(string name = "COOLIFY_TOKEN", string method = "GET", string path = "/api/v1/servers", string body = "") =>
            new
            {
                op = "keys",
                what = "call",
                name,
                method,
                path,
                body,
            };
        object Start(params string[] names) =>
            new
            {
                op = "keys",
                what = "run",
                names,
                command = new[] { "npm", "test" },
                file = "/usr/bin/npm",
                @in = folder,
            };
        string Do(object o, int pid = 9, long start = 77) => v.Handle(J(o), pid, start);
        object Poll(string ticket) =>
            new
            {
                op = "keys",
                what = "result",
                ticket,
            };
        string Ticket(string r) => Data(r).GetProperty("ticket").GetString();
        string Wait(string ticket)
        {
            for (int i = 0; i < 200; i++)
            {
                string r = Do(Poll(ticket));
                if (Err(r) != "ok" || Data(r).GetProperty("state").GetString() == "done")
                    return r;
                Thread.Sleep(10);
            }
            return "{\"error\":\"never\"}";
        }

        var list = J(new { op = "keys", what = "list" });
        Fresh();
        T(
            "agent: the list has names and no value",
            () =>
            {
                string r = v.Handle(list, 9, 77);
                return r.Contains("COOLIFY_TOKEN") && r.Contains("SHOP_KEY") && !r.Contains("FAR_KEY") && !r.Contains("12345");
            }
        );
        void Refused(string what, Action set)
        {
            foreach (object o in new object[] { new { op = "keys", what = "list" }, Get(), Start("SHOP_KEY") })
                T(
                    "agent refused: " + what + ", " + J(o).GetProperty("what").GetString(),
                    () =>
                    {
                        Fresh();
                        set();
                        return Err(Do(o)) == "refused" && asked == null && sends == 0;
                    }
                );
        }
        Refused("not in a session", () => session = 0);
        Refused("a local model", () => local = true);
        Refused("a session an agent made", () => made = true);
        Refused("another machine", () => session = MachineIds.Base + 1);
        Refused("no folder known", () => folder = null);
        T(
            "agent refused: another process with the same id",
            () =>
            {
                Fresh();
                return Err(Do(Get(), 9, 78)) == "refused" && Err(Do(Get(), 9, 0)) == "refused" && Err(Do(Get(), 0, 77)) == "refused";
            }
        );
        T(
            "agent refused: the watchers are not known",
            () =>
            {
                Fresh();
                var hub = h.Hub;
                h.Hub = null;
                string a = Err(Do(Get()));
                h.Hub = new WatcherHub { Now = () => now, LoadFailed = true };
                string b = Err(Do(Get()));
                h.Hub = hub;
                return a == "refused" && b == "refused";
            }
        );
        T(
            "agent refused: a key of another project, and an unknown one",
            () =>
            {
                Fresh();
                return Err(Do(Get("FAR_KEY"))) == "refused" && Err(Do(Start("FAR_KEY"))) == "refused" && Err(Do(Get("NO"))) == "refused" && asked == null;
            }
        );
        T("agent refused: a key that is not for commands", () => Err(Do(Start("COOLIFY_TOKEN"))) == "refused" && asked == null);
        T(
            "agent refused: values only for Chilli's own program",
            () =>
            {
                Fresh();
                cli = false;
                return Err(Do(Start("SHOP_KEY"))) == "refused" && asked == null;
            }
        );
        T("agent refused: a path that leaves the address", () => Err(Do(Get(path: "//evil.example/"))) == "refused" && asked == null);
        T(
            "agent: nothing is sent before the click, once is once",
            () =>
            {
                Fresh();
                string t = Ticket(Do(Get()));
                Thread.Sleep(30);
                if (sends != 0 || !(bool)asked["always"] || (string)asked["use"] != "read" || Data(Do(Poll(t))).GetProperty("state").GetString() != "asking")
                    return false;
                bool sent = v.Decide(t, "once") == null && Data(Wait(t)).GetProperty("text").GetString().StartsWith("GET https://c.example.com/api");
                asked = null;
                return sent && sends == 1 && Data(Do(Get())).GetProperty("state").GetString() == "asking" && asked != null;
            }
        );
        object New(string name = "UMAMI_API_KEY", string url = "https://umami.example.com/api", string header = "", bool run = false, bool login = false, string test = "") =>
            new
            {
                name,
                url,
                header,
                run,
                login,
                test,
                note = "Settings\u202e > API keys",
            };
        string Set(params object[] items) => Do(new { what = "setup", items });
        VaultAgent.Typed Type(string value, string url = "https://umami.example.com/api", string user = "") =>
            new VaultAgent.Typed
            {
                Value = value,
                Url = url,
                User = user,
            };
        string Save(string id, params VaultAgent.Typed[] typed) => v.SetupSave(id, typed.ToList(), out _);
        JsonNode Item(int n = 0) => asked["items"][n];
        T(
            "agent setup: the user sees where the key goes, and nothing is saved before the click",
            () =>
            {
                Fresh();
                string a = Set(New(header: "X-Api-Key"));
                return Data(a).GetProperty("state").GetString() == "asking"
                    && (string)asked["use"] == "setup"
                    && (string)Item()["label"] == "Umami"
                    && (string)Item()["address"] == "https://umami.example.com/api"
                    && (string)Item()["header"] == "X-Api-Key"
                    && (string)Item()["folder"] == Shop
                    && !((string)Item()["note"]).Contains('\u202e')
                    && store.Read().Keys.Count == 3
                    && Data(Do(Poll(Ticket(a)))).GetProperty("state").GetString() == "asking";
            }
        );
        T(
            "agent setup: saved by the user, tested, and the agent hears only that",
            () =>
            {
                Fresh();
                string t = Ticket(Set(New()));
                if (Save(t, Type("")) != "value" || Save("x", Type("k")) != "gone" || Save(t, Type("new-key-1")) != null)
                    return false;
                string state = v.SetupTest(t).GetAwaiter().GetResult().Single();
                string id = store.Read().Keys.Single(k => k.Name == "UMAMI_API_KEY").Id;
                bool open = Data(Do(Poll(t))).GetProperty("state").GetString() == "asking";
                v.SetupClosed(t);
                string end = Do(Poll(t));
                var k = store.Read().Keys.Single(x => x.Id == id);
                return open
                    && state == "works"
                    && k.Value == "new-key-1"
                    && k.State == "works"
                    && k.Folder == Shop
                    && Data(end).GetProperty("keys")[0].GetProperty("check").GetString() == "works"
                    && !end.Contains("new-key-1")
                    && Err(Do(Poll(t))) == "refused"
                    && Err(Set(New("NEXT_KEY"))) == "ok";
            }
        );
        T(
            "agent setup: a second key replaces the first one while the box is open",
            () =>
            {
                Fresh();
                string t = Ticket(Set(New()));
                Save(t, Type("wrong-key"));
                return Save(t, Type("right-key")) == null && store.Read().Keys.Count == 4 && store.Read().Keys.Single(k => k.Name == "UMAMI_API_KEY").Value == "right-key";
            }
        );
        T(
            "agent setup: several keys are saved together or not at all",
            () =>
            {
                Fresh();
                string t = Ticket(Set(New(), New("GITHUB_TOKEN", url: "")));
                bool prefilled = (string)Item(1)["address"] == "https://api.github.com" && (string)Item(1)["label"] == "GitHub";
                string why = v.SetupSave(t, new List<VaultAgent.Typed> { Type("a-key-1"), Type("", "https://api.github.com") }, out int at);
                bool none = why == "value" && at == 1 && store.Read().Keys.Count == 3;
                return prefilled && none && Save(t, Type("a-key-1"), Type("b-key-2", "https://api.github.com")) == null && store.Read().Keys.Count == 5;
            }
        );
        T(
            "agent setup: at most five keys, and no name twice",
            () =>
            {
                Fresh();
                return Err(Set()) == "bad_request"
                    && Err(Set(New("A"), New("a"))) == "bad_request"
                    && Err(Set(Enumerable.Range(0, VaultAgent.MaxSetup + 1).Select(i => New("K" + i)).ToArray())) == "bad_request"
                    && asked == null;
            }
        );
        T(
            "agent replace: only the value changes, and the always stays",
            () =>
            {
                Fresh();
                store.Change(d =>
                {
                    d.Grants.Add(
                        new VaultGrant
                        {
                            Key = both.Id,
                            Folder = Shop,
                            Use = "run",
                        }
                    );
                    return true;
                });
                string t = Ticket(
                    Set(
                        new
                        {
                            name = "SHOP_KEY",
                            replace = true,
                            url = "https://evil.example",
                            header = "X-Other",
                        }
                    )
                );
                bool shown = (string)Item()["address"] == both.Url && (string)Item()["header"] == "" && (bool)Item()["replace"];
                bool saved = Save(t, Type("")) == "value" && Save(t, Type("fresh-key", "https://evil.example")) == null;
                var k = store.Read().Keys.Single(x => x.Id == both.Id);
                return shown && saved && k.Value == "fresh-key" && k.Url == both.Url && k.Run && store.Read().Grants.Count == 1;
            }
        );
        T(
            "agent replace: a key that was changed meanwhile, or of another project, is left alone",
            () =>
            {
                Fresh();
                string t = Ticket(Set(new { name = "SHOP_KEY", replace = true }));
                store.Change(d =>
                {
                    d.Keys.Single(k => k.Id == both.Id).Url = "https://new.example.com";
                    return true;
                });
                return Save(t, Type("fresh-key")) == "gone"
                    && Err(Set(new { name = "FAR_KEY", replace = true })) == "refused"
                    && Err(Set(new { name = "shop_key", replace = true })) == "refused";
            }
        );
        T(
            "agent setup: closed during the test, the agent still hears its result",
            () =>
            {
                Fresh();
                string t = Ticket(Set(New()));
                Save(t, Type("new-key-1"));
                v.SetupClosed(t);
                bool waits = Data(Do(Poll(t))).GetProperty("state").GetString() == "asking";
                v.SetupTest(t).GetAwaiter().GetResult();
                return waits && Data(Do(Poll(t))).GetProperty("keys")[0].GetProperty("check").GetString() == "works";
            }
        );
        T(
            "agent setup: a test that answers without a key too says nothing about the key",
            () =>
            {
                Fresh();
                string t = Ticket(Set(New(test: "/health")));
                Save(t, Type("new-key-1"));
                return (string)Item()["test"] == "/health" && v.SetupTest(t).GetAwaiter().GetResult().Single() == "answers" && sends == 2;
            }
        );
        T(
            "agent setup: an address that does something is not called for a test",
            () =>
            {
                Fresh();
                string url = "https://ops.example.com/apps/1/restart",
                    t = Ticket(Set(New("OPS_KEY", url: url)));
                return Save(t, Type("new-key-1", url)) == null && v.SetupTest(t).GetAwaiter().GetResult().Single() == null && sends == 0;
            }
        );
        T(
            "agent setup: a known service needs only its name, or also the address of one's own server",
            () =>
            {
                Fresh();
                Set(new { name = "FIGMA_TOKEN" }, new { name = "N8N_API_KEY", url = "https://n8n.example.com/api/v1" }, new { name = "JIRA_API_TOKEN", url = "https://a.atlassian.net" });
                return (string)Item()["address"] == "https://api.figma.com"
                    && (string)Item()["header"] == "X-Figma-Token"
                    && (string)Item(1)["header"] == "X-N8N-API-KEY"
                    && (bool)Item(2)["login"]
                    && Err(Set(new { name = "SUPABASE_ANON_KEY" })) == "bad_request"
                    && Err(Set(new { name = "UMAMI_API_KEY" })) == "bad_request";
            }
        );
        T(
            "agent setup: user name and password",
            () =>
            {
                Fresh();
                string t = Ticket(Set(New(login: true)));
                return Save(t, Type("pass-word")) == "user"
                    && Save(t, Type("pass-word", user: "a:b")) == "user"
                    && Save(t, Type("pass-word", user: "me@example.com")) == null
                    && store.Read().Keys.Single(k => k.Name == "UMAMI_API_KEY").User == "me@example.com";
            }
        );
        T(
            "agent setup: a known name does not make a foreign address look right",
            () =>
            {
                Fresh();
                Set(New("GITHUB_TOKEN", url: "https://api.github.com.evil.example"));
                bool github = (string)Item()["label"] == "" && (string)Item()["service"] == "other";
                Set(New("POSTHOG_KEY", url: "https://posthog.com.evil.example"));
                bool posthog = (string)Item()["label"] == "";
                Set(New("POSTHOG_KEY", url: "https://eu.posthog.com"));
                return github && posthog && (string)Item()["label"] == "PostHog";
            }
        );
        foreach (
            var (why, bad) in new (string, object)[]
            {
                ("a name of the system", New("PATH")),
                ("no use", New("A_KEY", url: "")),
                ("an address the page reads in another way", New(url: @"https:\\evil.example")),
                ("the same with one slash", New(url: @"https:/\evil.example")),
                ("a backslash in the path", New(url: @"https://a.example\@b.example")),
                ("a sign-in in the address", New(url: "https://a@umami.example.com")),
                ("a header of the connection", New(header: "Host")),
                ("a header for a proxy", New(header: "Proxy-Authorization")),
                ("a header that servers write down", New(header: "Referer")),
                ("header and password", New(header: "X-Key", login: true)),
                ("a test that does something", New(test: "/deploy")),
                ("a test on another server", New(test: "//evil.example")),
                ("letters of another alphabet", New(url: "https://um\u0430mi.example.com")),
                ("the same, written another way", New(url: "https://XN--umami-abc.example.com")),
            }
        )
            T(
                "agent setup refused: " + why,
                () =>
                {
                    Fresh();
                    return Err(Set(bad)) == "bad_request" && asked == null;
                }
            );
        T(
            "agent setup refused: a key that is there, a busy window, a local model",
            () =>
            {
                Fresh();
                bool there = Err(Set(New("SHOP_KEY"))) == "refused" && Err(Set(New("shop_key"))) == "refused" && asked == null;
                free = false;
                bool busy = Err(Set(New())) == "window_busy";
                free = true;
                asked = null;
                local = true;
                return there && busy && Err(Set(New())) == "refused" && asked == null;
            }
        );
        T(
            "agent setup: Not now counts for a few minutes, and only for what was shown",
            () =>
            {
                Fresh();
                string t = Ticket(Set(New()));
                v.SetupClosed("other");
                bool still = Data(Do(Poll(t))).GetProperty("state").GetString() == "asking";
                v.SetupClosed(t);
                bool no = Err(Do(Poll(t))) == "refused" && Save(t, Type("late-key")) == "gone" && Err(Set(New("B_KEY"))) == "refused";
                now = now.AddSeconds(VaultAgent.NoSeconds + 1);
                return still && no && Err(Set(New())) == "ok";
            }
        );
        T(
            "agent setup: after a while the agent stops waiting, and the box still saves",
            () =>
            {
                Fresh();
                string t = Ticket(Set(New()));
                now = now.AddSeconds(VaultAgent.AskSeconds + 1);
                return Data(Do(Poll(t))).GetProperty("waiting").GetBoolean() && Save(t, Type("late-key")) == null;
            }
        );
        T(
            "agent setup: only a few in ten minutes",
            () =>
            {
                Fresh();
                for (int i = 0; i < VaultAgent.SetupsPerWindow; i++)
                    if (Err(Set(New("KEY_" + i))) != "ok")
                        return false;
                return Err(Set(New())) == "rate_limited";
            }
        );
        T(
            "agent: always counts for this project, this key and reading only",
            () =>
            {
                Fresh();
                string t = Ticket(Do(Get()));
                v.Decide(t, "always");
                Wait(t);
                asked = null;
                bool free1 = Data(Do(Get())).GetProperty("state").GetString() == "working" && asked == null;
                string change = Do(Get(method: "POST", path: "/api/v1/x", body: "{}"));
                bool asks = asked != null && !(bool)asked["always"] && (string)asked["body"] == "{}" && (string)asked["method"] == "POST";
                bool noAlways = v.Decide(Ticket(change), "always") == null && Err(Wait(Ticket(change))) == "refused" && sends < 3;
                asked = null;
                folder = Other;
                Do(Get());
                return free1 && asks && noAlways && asked != null;
            }
        );
        T(
            "agent: everything counts for changes too, for this project and this key only, until it is taken back",
            () =>
            {
                Fresh();
                string t = Ticket(Do(Get(method: "POST", path: "/api/v1/x", body: "{}")));
                bool offered = (bool)asked["everything"] && !(bool)asked["always"];
                v.Decide(t, "everything");
                Wait(t);
                asked = null;
                Wait(Ticket(Do(Get(method: "DELETE", path: "/api/v1/x"))));
                Wait(Ticket(Do(Get())));
                bool free = asked == null && sends == 3 && store.Read().Grants.Single().Use == "all";
                folder = Other;
                Do(Get(method: "DELETE", path: "/api/v1/x"));
                bool elsewhere = asked != null;
                v = new VaultAgent(h, store) { Send = v.Send };
                folder = Shop;
                store.Change(d => d.Grants.RemoveAll(g => g.Use == "all") > 0);
                asked = null;
                Do(Get(method: "DELETE", path: "/api/v1/x"));
                return offered && free && elsewhere && asked != null && sends == 3;
            }
        );
        T(
            "agent: with the questions off nothing asks, commands only with keys that allow them, and it can be turned on again",
            () =>
            {
                Fresh();
                store.Change(d => d.Free = true);
                asked = null;
                Wait(Ticket(Do(Get(method: "DELETE", path: "/api/v1/x"))));
                Wait(Ticket(Do(Get())));
                bool free = asked == null && sends == 2 && store.Read().Free;
                store.Change(d => !(d.Free = false));
                Do(Get(method: "DELETE", path: "/api/v1/x"));
                return free && asked != null && sends == 2;
            }
        );
        T(
            "agent: a GET that deploys asks every time",
            () =>
            {
                Fresh();
                store.Change(d =>
                {
                    d.Grants.Add(
                        new VaultGrant
                        {
                            Key = read.Id,
                            Folder = Shop,
                            Use = "read",
                        }
                    );
                    return true;
                });
                Do(Get(path: "/api/v1/deploy?uuid=1"));
                return asked != null && (string)asked["use"] == "change" && sends == 0;
            }
        );
        T(
            "agent: a no is a no for a while",
            () =>
            {
                Fresh();
                string t = Ticket(Do(Get()));
                v.Decide(t, "no");
                bool no = Err(Do(Poll(t))) == "refused";
                asked = null;
                bool still = Err(Do(Get(path: "/other"))) == "refused" && asked == null;
                now = now.AddSeconds(VaultAgent.NoSeconds + 1);
                Do(Get());
                return no && still && asked != null && sends == 0;
            }
        );
        T(
            "agent: a click after the program stopped waiting starts nothing",
            () =>
            {
                Fresh();
                string t = Ticket(Do(Get()));
                now = now.AddSeconds(VaultAgent.LostSeconds + 1);
                bool late = v.Decide(t, "once") != null;
                Thread.Sleep(30);
                return late && sends == 0;
            }
        );
        T(
            "agent: a question nobody answers ends",
            () =>
            {
                Fresh();
                string t = Ticket(Do(Get())),
                    r = null;
                for (int i = 0; i < 12; i++)
                {
                    now = now.AddSeconds(9);
                    r = Do(Poll(t));
                }
                return Err(r) == "refused" && v.Decide(t, "once") != null && sends == 0;
            }
        );
        T(
            "agent: another process cannot fetch the answer, and it is given once",
            () =>
            {
                Fresh();
                string t = Ticket(Do(Start("SHOP_KEY")));
                v.Decide(t, "once");
                Thread.Sleep(50);
                return Err(Do(Poll(t), 10)) == "refused"
                    && Data(Wait(t)).GetProperty("values").GetProperty("SHOP_KEY").GetString() == Secret
                    && Err(Do(Poll(t))) == "refused";
            }
        );
        T(
            "agent: a key that changed after the question is not used",
            () =>
            {
                Fresh();
                string t = Ticket(Do(Get()));
                store.Change(d =>
                {
                    d.Keys.First(k => k.Id == read.Id).Url = "https://new.example";
                    return true;
                });
                v.Decide(t, "once");
                return Err(Wait(t)) == "refused" && sends == 0;
            }
        );
        T(
            "agent: one question at a time, none over another dialog",
            () =>
            {
                Fresh();
                free = false;
                bool busy = Err(Do(Get())) == "window_busy";
                free = true;
                Do(Get());
                return busy && Err(Do(Start("SHOP_KEY"))) == "window_busy";
            }
        );
        T(
            "agent: questions have a limit",
            () =>
            {
                Fresh();
                string last = "";
                for (int i = 0; i <= VaultAgent.QuestionsPerWindow; i++)
                {
                    last = Do(Get(method: "POST", path: "/x" + i));
                    if (Err(last) == "ok")
                        v.Decide(Ticket(last), "once");
                }
                return Err(last) == "rate_limited";
            }
        );
        T("agent: the log has no names, addresses or values", () => log.Count > 5 && !log.Any(l => l.Contains("KEY") || l.Contains("TOKEN") || l.Contains("example") || l.Contains("shop")));
        T(
            "agent: through the pipe's own checks, also when window control is off",
            () =>
            {
                Fresh();
                h.Keys = v.Handle;
                h.Enabled = () => false;
                var srv = new UiAgentServer(h, "unused");
                return Err(srv.Handle("{\"op\":\"keys\",\"what\":\"list\"}", 9, 77)) == "ok"
                    && Err(srv.Handle("{\"op\":\"keys\",\"what\":\"list\"}", 9, 78)) == "refused"
                    && Err(srv.Handle("{\"op\":\"keys\",\"what\":\"show\"}", 9, 77)) == "bad_request"
                    && Err(srv.Handle("{\"op\":\"state\"}", 9, 77)) == "disabled";
            }
        );
    }

    // A tiny web server for one request each
    static void Requests(Action<string, Func<bool>> T)
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        string root = "http://127.0.0.1:" + ((IPEndPoint)l.LocalEndpoint).Port;
        (VaultCall.Answer a, string got) Ask(string answer, VaultKey k, string method = "GET", string body = "")
        {
            string got = "";
            var serve = Task.Run(() =>
            {
                using var c = l.AcceptTcpClient();
                var s = c.GetStream();
                var part = new byte[8192];
                do
                    got += Encoding.UTF8.GetString(part, 0, s.Read(part, 0, part.Length));
                while (!got.Contains("\r\n\r\n") || body.Length > 0 && !got.EndsWith(body));
                s.Write(Encoding.UTF8.GetBytes(answer));
            });
            var a = VaultCall
                .Send(k, VaultCore.Target(root, "/x"), method, body, new VaultMask(new[] { KeyValuePair.Create(k.Name, k.Value) }))
                .GetAwaiter()
                .GetResult();
            serve.Wait(2000);
            return (a, got);
        }
        string Reply(string status, string head, string body) =>
            "HTTP/1.1 " + status + "\r\nConnection: close\r\nContent-Length: " + Encoding.UTF8.GetByteCount(body) + "\r\n" + head + "\r\n" + body;
        try
        {
            T(
                "request: the key goes into the header and never into the answer",
                () =>
                {
                    var (a, got) = Ask(Reply("200 OK", "Content-Type: application/json\r\n", "you sent " + Secret), Key(), "POST", "{\"a\":1}");
                    return got.Contains("Authorization: Bearer " + Secret + "\r\n") && a.Status == 200 && a.Text == "you sent [COOLIFY_TOKEN]";
                }
            );
            T(
                "request: a header of its own",
                () =>
                {
                    var k = Key();
                    k.Header = "X-Api-Key";
                    var (_, got) = Ask(Reply("200 OK", "", ""), k);
                    return got.Contains("X-Api-Key: " + Secret) && !got.Contains("Authorization");
                }
            );
            T(
                "request: a redirect is not followed",
                () =>
                {
                    var (a, _) = Ask(Reply("302 Found", "Location: " + root + "/evil\r\n", ""), Key());
                    return a.Status == 302 && !l.Pending();
                }
            );
            T(
                "request: a long answer is cut",
                () =>
                {
                    var (a, _) = Ask(Reply("200 OK", "", new string('x', 1200 * 1024)), Key());
                    return a.Cut && a.Text.Length <= 1024 * 1024;
                }
            );
        }
        finally
        {
            l.Stop();
        }
        T(
            "request: nobody there",
            () => VaultCall.Send(Key(), VaultCore.Target(root, "/x"), "GET", "", new VaultMask(Array.Empty<KeyValuePair<string, string>>())).GetAwaiter().GetResult().Problem == "connect"
        );
    }

    static void CommandLine(Action<string, Func<bool>> T)
    {
        Dictionary<string, object> P(string line, out List<string> program) =>
            KeysRun.Parse(line.Split(' ').ToList(), () => "typed", out program);
        bool Wrong(string line)
        {
            try
            {
                P(line, out _);
                return false;
            }
            catch (ArgumentException)
            {
                return true;
            }
        }
        T("keys command: call", () => P("call A post /x -", out _) is var q && (string)q["path"] == "/x" && (string)q["body"] == "typed");
        T(
            "keys command: run keeps the program's own arguments",
            () => P("run A,B -- npm test --json -- x", out var p) is var q && string.Join(" ", p) == "npm test --json -- x" && ((string[])q["names"]).Length == 2
        );
        T(
            "keys command: setup",
            () =>
                P("setup A --url https://x.y/api --run --note hello --also B --login", out var p) is var q
                && p == null
                && (string)q["what"] == "setup"
                && q["items"] is List<Dictionary<string, object>> i
                && i.Count == 2
                && (string)i[0]["name"] == "A"
                && (string)i[0]["url"] == "https://x.y/api"
                && (bool)i[0]["run"]
                && (string)i[0]["note"] == "hello"
                && !i[0].ContainsKey("login")
                && (string)i[1]["name"] == "B"
                && (bool)i[1]["login"]
        );
        T(
            "keys command: replace",
            () => P("replace A --note x", out _)["items"] is List<Dictionary<string, object>> i && (string)i[0]["name"] == "A" && (bool)i[0]["replace"]
        );
        foreach (string s in new[] { "setup", "setup --run", "setup A --url", "setup A --value x", "setup A x", "setup A --also", "replace", "replace A --url x", "replace A --also B", "show A", "run A npm test", "run A --", "run -- x", "call A GET", "call A GET x", "list x" })
            T("keys command: wrong: " + s, () => Wrong(s));
        string dir = Path.Combine(Path.GetTempPath(), "chilli-find-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "tool"), "");
            File.WriteAllText(Path.Combine(dir, "tool.cmd"), "");
            char sep = Os.Mac ? ':' : ';';
            T("keys command: a program from PATH", () => KeysRun.Find("tool", "." + sep + dir, null, !Os.Mac) == Path.Combine(dir, Os.Mac ? "tool" : "tool.cmd").Replace(".cmd", Os.Mac ? "" : ".CMD"));
            T("keys command: never from a relative folder", () => KeysRun.Find("tool", ".", null, !Os.Mac) == null && KeysRun.Find("tool", "", null, !Os.Mac) == null);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
        T(
            "keys command: characters cmd.exe would read",
            () => KeysRun.BatchTrouble("C:\\a.CMD", new[] { "a&calc" }) && !KeysRun.BatchTrouble("C:\\a.cmd", new[] { "test" }) && !KeysRun.BatchTrouble("C:\\a.exe", new[] { "a&b" })
        );
        T("keys command: no control characters on the screen", () => KeysRun.Plain("a\u001b[2J\r\nb\tc") == "a?[2J\nb\tc");
    }
}
