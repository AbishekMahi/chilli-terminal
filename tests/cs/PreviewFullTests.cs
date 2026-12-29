using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

// What agents can do in the preview since they have every command: names of elements, keys, files (app/PreviewWords.cs), the video
// (app/PreviewVideo.cs), chilli-cli preview, and the note that agents get.
static class PreviewFullTests
{
    static Dictionary<string, object> Parse(params string[] a)
    {
        return PreviewCli.Parse(a.ToList(), out _);
    }

    static bool Wrong(params string[] a)
    {
        try
        {
            Parse(a);
            return false;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    static string Show(string sub, string json)
    {
        PreviewCli.Read(json, out var d, out string code, out _);
        return code ?? PreviewCli.Human(sub, d);
    }

    static string Fields(params string[] a)
    {
        return string.Join(
            ";",
            ((List<object>)Parse(new[] { "fill" }.Concat(a).ToArray())["fields"])
                .Cast<Dictionary<string, string>>()
                .Select(x => x["ref"] + "|" + x["text"])
        );
    }

    // A small reader of the format, so that the writer is not checked with itself.
    static List<int[]> GifRead(byte[] b, int width, int height)
    {
        var all = new List<int[]>();
        var now = new int[width * height];
        int at = 13;
        while (b[at] != 0x3B)
        {
            if (b[at] == 0x21)
            {
                at += 2;
                while (b[at] != 0)
                    at += b[at] + 1;
                at++;
                continue;
            }
            int U(int i) => b[at + i] | b[at + i + 1] << 8;
            int left = U(1),
                top = U(3),
                w = U(5),
                h = U(7);
            int colours = at + 10;
            at += 11 + 768;
            var data = new List<byte>();
            while (b[at] != 0)
            {
                data.AddRange(b.Skip(at + 1).Take(b[at]));
                at += b[at] + 1;
            }
            at++;
            var table = new List<byte[]>();
            void Fresh()
            {
                table.Clear();
                for (int i = 0; i < 258; i++)
                    table.Add(new[] { (byte)i });
            }
            Fresh();
            var got = new List<byte>();
            byte[] before = null;
            int size = 9;
            for (int bit = 0; ; )
            {
                int code = 0;
                for (int i = 0; i < size; i++, bit++)
                    code |= (data[bit >> 3] >> (bit & 7) & 1) << i;
                if (code == 257)
                    break;
                if (code == 256)
                {
                    Fresh();
                    size = 9;
                    before = null;
                    continue;
                }
                var run = code < table.Count ? table[code] : before.Append(before[0]).ToArray();
                got.AddRange(run);
                if (before != null && table.Count < 4096)
                    table.Add(before.Append(run[0]).ToArray());
                if (table.Count == 1 << size && size < 12)
                    size++;
                before = run;
            }
            if (got.Count != w * h)
                throw new InvalidDataException("pixels: " + got.Count);
            for (int i = 0; i < got.Count; i++)
                now[(top + i / w) * width + left + i % w] =
                    b[colours + got[i] * 3] << 16 | b[colours + got[i] * 3 + 1] << 8 | b[colours + got[i] * 3 + 2];
            all.Add((int[])now.Clone());
        }
        return all;
    }

    public static void Run(Action<string, Func<bool>> T)
    {
        string dir = Path.Combine(Path.GetTempPath(), "chilli-preview-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(dir);
        try
        {
            Tests(dir, T);
        }
        finally
        {
            Directory.Delete(dir, true); // made above
        }
    }

    static void Tests(string dir, Action<string, Func<bool>> T)
    {
        T(
            "elements by selector and by words",
            () =>
                PreviewWords.Find("#id").Css == "#id"
                && PreviewWords.Find(".a > b").Css == ".a > b"
                && PreviewWords.Find("css=nav a").Css == "nav a"
                && PreviewWords.Find("testid=save").Css.Contains("save")
                && PreviewWords.Find("button=Sign in").Role == "button"
                && PreviewWords.Find("button=Sign in").Name == "Sign in"
                && PreviewWords.Find("text=Hello").Name == "Hello"
                && PreviewWords.Find("text=Hello").Role == ""
                && PreviewWords.Find("main").Css == "main,[role=main]"
                && PreviewWords.Find("navigation").Css == "nav,[role=navigation]"
                && PreviewWords.Find("main > p").Css == "main > p"
                && PreviewWords.Find("form.pay").Css == "form.pay"
                && PreviewWords.Find("main menu") == null
                && PreviewWords.Find("just words") == null
        );
        T(
            "keys with others held down",
            () =>
                PreviewWords.Key("ctrl+shift+k", out int m) != null
                && m == (PreviewWords.Ctrl | PreviewWords.Shift)
                && PreviewWords.Key("enter", out m) != null
                && m == 0
                && PreviewWords.Key("ctrl+nokey", out _) == null
                && PreviewWords.Mods("shift,alt") == (PreviewWords.Shift | PreviewWords.Alt)
                && PreviewWords.Mods("shift,x") == -1
                && PreviewWords.Mods(null) == 0
        );
        T(
            "the clipboard of the user is not for agents",
            () =>
                new[] { "ctrl+c", "ctrl+v", "ctrl+x", "ctrl+shift+v", "shift+insert", "meta+v" }.All(k =>
                {
                    var key = PreviewWords.Key(k, out int m);
                    return key == null || PreviewWords.IsClipboard(key, m);
                }) && !PreviewWords.IsClipboard(PreviewWords.Key("ctrl+a", out int a), a)
        );
        T(
            "patterns for addresses",
            () =>
                PreviewWords.Glob("**/api/*").IsMatch("https://a.b/x/api/users")
                && !PreviewWords.Glob("**/api/*").IsMatch("https://a.b/x/other")
                && PreviewWords.Glob("https://a.b/?").IsMatch("https://a.b/c")
        );
        T(
            "find: words, and patterns that are wrong",
            () =>
                PreviewWords.Matcher("Hello")("say hello")
                && PreviewWords.Matcher("/h.llo/i")("HALLO")
                && !PreviewWords.Matcher("/h.llo/")("HALLO")
                && PreviewWords.Matcher("/(/") == null
        );
        T(
            "find shows the lines around",
            () => PreviewWords.FindIn("a\nb\nHIT\nc\nd", s => s == "HIT", 1, 5, out int n).Contains("b\nHIT\nc") && n == 1
        );
        T(
            "files: only of the session, no secrets",
            () =>
            {
                string root = Path.Combine(dir, "files-of-session"),
                    other = Path.Combine(dir, "files-elsewhere");
                Directory.CreateDirectory(root);
                Directory.CreateDirectory(other);
                string F(string folder, string name)
                {
                    string p = Path.Combine(folder, name);
                    Directory.CreateDirectory(folder);
                    File.WriteAllText(p, "x");
                    return p;
                }
                var mine = new[] { root };
                return PreviewWords.FileRefused(F(root, "a.txt"), mine) == null
                    && new[] { ".env", "id_rsa", "key.pem" }.All(n => PreviewWords.FileRefused(F(root, n), mine) != null)
                    && PreviewWords.FileRefused(F(other, "a.txt"), mine) != null
                    && PreviewWords.FileRefused(Path.Combine(root, "..", "files-elsewhere", "a.txt"), mine) != null
                    && PreviewWords.FileRefused("a.txt", mine) != null
                    && PreviewWords.FileRefused(Path.Combine(root, "none.txt"), mine) != null
                    && PreviewWords.FileRefused(F(root, "b.txt"), new string[0]) != null
                    && PreviewWords.TextIn("cmVhbA==") == "real"
                    && PreviewWords.TextIn("AAEC") == null
                    && PreviewWords.TextIn("no base64") == null
                    && PreviewWords.Matcher("/(?<=a)b/") == null
                    && PreviewWords.Matcher("/(a+)+$/")(new string('a', 5000) + "b") == false
                    && PreviewWords.FileRefused(F(Path.Combine(root, ".codex"), "auth.json"), mine) != null
                    && PreviewWords.FileRefused(F(Path.Combine(root, "AppData"), "a.txt"), mine) != null
                    && PreviewWords.FileRefused(F(Path.Combine(root, "library"), "a.txt"), mine) != null;
            }
        );
        T(
            "video: a file with every picture",
            () =>
            {
                string file = Path.Combine(dir, "v.avi");
                var jpeg = new byte[] { 0xff, 0xd8, 1, 2, 3, 0xff, 0xd9 };
                using (var v = new PreviewVideo(file, 64, 48, 10))
                {
                    v.Add(jpeg);
                    v.Add(null);
                    v.Add(jpeg);
                    if (v.Frames != 3)
                        return false;
                }
                var b = File.ReadAllBytes(file);
                return Encoding.ASCII.GetString(b, 0, 4) == "RIFF"
                    && BitConverter.ToInt32(b, 4) == b.Length - 8
                    && Encoding.ASCII.GetString(b, 8, 4) == "AVI "
                    && Encoding.ASCII.GetString(b).Contains("idx1");
            }
        );
        T(
            "gif: every pixel comes back, also with many colours and a small change",
            () =>
            {
                const int w = 150,
                    h = 90;
                var many = new byte[w * h * 3];
                new Random(7).NextBytes(many);
                var next = (byte[])many.Clone();
                for (int x = 0; x < 30; x++)
                    next[(20 * w + 40 + x) * 3] ^= 0xff;
                using (var ms = new MemoryStream())
                {
                    var flat = new byte[w * h * 3];
                    for (int i = 0; i < flat.Length; i++)
                        flat[i] = (byte)(i % 3 == 0 ? 207 : i % 3 == 1 ? 63 : 41);
                    PreviewGif.Write(ms, w, h, new[] { (many, 20), (next, 20), (next, 100), (flat, 100) });
                    var frames = GifRead(ms.ToArray(), w, h);
                    return frames.Count == 4
                        && frames[0].Distinct().Count() > 200
                        && frames[0].Zip(frames[1], (a, b) => a != b).Count(x => x) is > 0 and <= 30
                        && frames[1].Skip(1).SequenceEqual(frames[2].Skip(1)) // nothing new is written as one pixel
                        && frames[3].All(x => x == 0xcf3f29);
                }
            }
        );
        T(
            "ask first: the words that count, not the ones that only sound so",
            () =>
                new[] { "Buy now", "Place your order", "Pay €20", "Jetzt kaufen", "Complete purchase" }.All(x => PreviewRisk.Kind(x) == "pay")
                && new[] { "Delete", "Delete repository", "Close my account", "Konto löschen" }.All(x => PreviewRisk.Kind(x) == "delete")
                && new[] { "Send", "Post", "Publish", "Submit application", " send \n message " }.All(x => PreviewRisk.Kind(x) == "send")
                && new[] { "Authorize app", "Create account", "Allow access" }.All(x => PreviewRisk.Kind(x) == "access")
                && new[] { null, "", "Search", "Next", "Add to cart", "Post office opening hours", "Display", "Payload", "Send feedback later maybe", "Log in", "Undelete" }.All(
                    x => PreviewRisk.Kind(x) == null
                )
                && PreviewRisk.Kind("Donate", true) == null
                && PreviewRisk.Kind("Sign up", true) == null
                && PreviewRisk.Kind("Authorize app", true) == "access"
                && new[] { "Send (Ctrl-Enter)", "Send \u2192", "\u2708 Send", "Comment" }.All(x => PreviewRisk.Kind(x) == "send")
                && PreviewRisk.Kind("Comments (12)") == null
                && PreviewRisk.Read("{\"good\":true,\"sends\":true,\"id\":7}") is { Sends: true, Id: 7, Pays: false }
                && PreviewRisk.Kind("Delete", true) == "delete"
                && PreviewRisk.Kind("Subscribe to our newsletter", false, true) == null
                && PreviewRisk.Kind("Make public", false, true) == "access"
                && PreviewRisk.Read("{\"good\":true,\"label\":\" Buy  now \",\"card\":true}") is { Label: "Buy now", Good: true, Card: true, Link: false }
                && new[] { null, "", "7", "[]", "{\"label\":4}" }.All(x => PreviewRisk.Read(x) is { Label: "", Good: false, Card: false })
        );
        T(
            "1password: only the sign-ins of this website",
            () =>
            {
                string list =
                    "[{\"id\":\"abc1\",\"title\":\"Shop\",\"additional_information\":\"anna\",\"urls\":[{\"href\":\"https://shop.example/login\"}]},{\"id\":\"abc2\",\"title\":\"Other\",\"urls\":[{\"href\":\"https://evil-shop.example\"}]},{\"id\":\"--x\",\"urls\":[{\"href\":\"https://shop.example\"}]},{\"id\":\"n\"}]";
                var got = OnePassword.Fields("{\"fields\":[{\"purpose\":\"USERNAME\",\"value\":\"anna\"},{\"purpose\":\"PASSWORD\",\"value\":\"p w\"},{\"label\":\"note\",\"value\":\"x\"}]}");
                return OnePassword.Fitting(list, "shop.example").Single().User == "anna"
                    && OnePassword.Fitting(list, "my.shop.example").Count == 1
                    && OnePassword.Fits("www.a.com", "login.a.com")
                    && !OnePassword.Fits("https://login.a.com", "a.com")
                    && !OnePassword.Fits("https://a.com", "a.com.evil.org")
                    && !OnePassword.Fits("https://a.com", "nota.com")
                    && !OnePassword.Fits("com", "a.com")
                    && got == ("anna", "p w")
                    && OnePassword.Fields("{}") == null;
            }
        );
        T(
            "steps: kept as commands that run reads again, never a password",
            () =>
            {
                List<string> Kept(string t, string json, params string[] names)
                {
                    var d = new Dictionary<string, string>();
                    for (int i = 0; i < names.Length; i += 2)
                        d[names[i]] = names[i + 1];
                    return PreviewSteps.Commands("preview." + t, JsonDocument.Parse(json).RootElement, d);
                }
                string say = "say \"hi\" \\ 'x' #1";
                string typed = Kept("type", JsonSerializer.Serialize(new { @ref = "e4", text = say, enter = true }), "e4", "textbox=Full name").Single();
                var back = PreviewCli.Steps(typed).Single();
                string secret = string.Join("\n", Kept("type", "{\"ref\":\"e5\",\"text\":\"geheim\"}", "e5", PreviewSteps.Secret + "#pw"));
                string filled = string.Join("\n", Kept("fill", "{\"fields\":[{\"ref\":\"e4\",\"text\":\"Anna B\"},{\"ref\":\"e5\",\"text\":\"geheim\"}]}", "e4", "textbox=Full name", "e5", PreviewSteps.Secret + "#pw"));
                return back.SequenceEqual(new[] { "type", "textbox=Full name", say, "--enter" })
                    && !secret.Contains("geheim")
                    && secret.StartsWith("handover ")
                    && !filled.Contains("geheim")
                    && PreviewCli.Steps(filled.Split('\n')[0]).Single().SequenceEqual(new[] { "fill", "textbox=Full name=Anna B" })
                    && !string.Join(" ", Kept("type", "{\"ref\":\"#pw\",\"text\":\"geheim\"}")).Contains("geheim") // nobody looked what the field is
                    && Kept("key", "{\"key\":\"g\"}").Single().StartsWith("# not kept")
                    && Kept("key", "{\"key\":\"enter\"}").Single() == "key enter"
                    && Kept("fill", "{\"fields\":[{\"ref\":\"e4\",\"text\":\"Anna\"}]}", "e4", "testid=q=evil").Single() == "type testid=q=evil Anna"
                    && PreviewSteps.Names("button", new string('a', 500), new string[0]).Count == 0
                    && Kept("click", "{\"ref\":\"e9\"}").Single().StartsWith("# not kept")
                    && Kept("type", "{\"ref\":\"#a\",\"text\":\"one\\ntwo\"}").Single().StartsWith("# not kept")
                    && Kept("scroll", "{\"by\":600}").Single() == "scroll 600";
            }
        );
        T(
            "cli: fill finds where the element ends",
            () =>
                Fields("e12=Anna") == "e12|Anna"
                && Fields("e12=a=b") == "e12|a=b"
                && Fields("textbox=Name=Anna", "#x=on") == "textbox=Name|Anna;#x|on"
                && Fields("[name=q]=words") == "[name=q]|words"
                && Fields("css=input[name=q]=w") == "css=input[name=q]|w"
                && Wrong("fill")
                && Wrong("fill", "e12")
        );
        T(
            "cli: the new commands become calls",
            () =>
                (string)Parse("uncheck", "e1")["t"] == "preview.check"
                && (bool)Parse("uncheck", "e1")["off"]
                && (string)Parse("keydown", "shift")["t"] == "preview.hold"
                && (string)Parse("mouse", "drag", "1", "2", "3", "4")["do"] == "drag"
                && (double)Parse("mouse", "drag", "1", "2", "3", "4")["y2"] == 4
                && (bool)Parse("tab", "new", "--context", "a")["incognito"]
                && (string)Parse("dialog", "accept", "x")["text"] == "x"
                && !(bool)Parse("dialog", "dismiss")["accept"]
                && (int)Parse("wait", "--time", "1.5")["ms"] == 1500
                && (string)Parse("route", "**/a", "--body", "x")["do"] == "add"
                && ((Dictionary<string, string>)Parse("headers", "A: b:c")["headers"])["A"] == "b:c"
                && (string)Parse("storage", "session", "get", "k")["kind"] == "session"
                && Wrong("mouse", "fly")
                && Wrong("dialog")
                && Wrong("online", "maybe")
                && Wrong("request", "x")
                && Wrong("eval")
                && Wrong("screenshot", "--type", "bmp")
                && Wrong("upload", "no-such-file.txt")
        );
        T(
            "cli: steps of a file",
            () =>
            {
                var s = PreviewCli.Steps(
                    "# note\n\nopen \"http://a/b c\"\r\nchilli-cli preview type '#x' \"say \\\"hi\\\"\"\ntype e1 \"\"\n"
                );
                return s.Count == 3
                    && s[0].SequenceEqual(new[] { "open", "http://a/b c" })
                    && s[1].SequenceEqual(new[] { "type", "#x", "say \"hi\"" })
                    && s[2][2] == "";
            }
        );
        T(
            "cli: steps never start other steps, quotes must close",
            () =>
                new[] { "run other.txt", "click \"a" }.All(x =>
                {
                    try
                    {
                        PreviewCli.Steps(x);
                        return false;
                    }
                    catch (ArgumentException)
                    {
                        return true;
                    }
                })
        );
        T(
            "cli: answers as text",
            () =>
                Show("eval", "{\"ok\":true,\"value\":{\"a\":1}}") == "{\"a\":1}"
                && Show("eval", "{\"ok\":true,\"value\":\"x\\u001b[31my\"}").IndexOf('\u001b') < 0
                && Show("click", "{\"ok\":true,\"dialog\":{\"type\":\"prompt\",\"message\":\"Name?\"}}").Contains("Name?")
                && Show("click", "{\"ok\":true,\"chooser\":true}").Contains("upload")
                && Show("video", "{\"ok\":true}") == "ok"
        );
        T(
            "cli: the help names every command",
            () =>
                new[]
                {
                    "fill",
                    "check",
                    "upload",
                    "drop",
                    "mouse",
                    "dialog",
                    "highlight",
                    "incognito",
                    "emulate",
                    "pick",
                    "video",
                    "trace",
                    "run",
                    "eval",
                    "cookies",
                    "storage",
                    "saved",
                    "route",
                    "request",
                    "online",
                    "headers",
                    "auth",
                    "permission",
                    "record",
                    "verify",
                    "pdf",
                    "locator",
                    "full",
                    "downloads",
                }.All(x => PreviewCli.Usage.Contains(x))
        );
        T("web filter: nothing of this computer, whatever the name", () => Through(PreviewUrl.AddressesPublic, "localhost") == "2");
        T("web filter: an address as numbers too", () => Through(PreviewUrl.AddressesPublic, "127.0.0.1") == "2");
        T("web filter: what is allowed arrives, both ways and to the end", () => Through(a => true, "localhost") == "0hello back");
        T(
            "hint: Codex and OpenCode get it too, and the user's own setting wins",
            () =>
            {
                string s = AgentHint.WithPowerShell("x", "a b\\it's.md");
                using (var d = JsonDocument.Parse(AgentHint.OpenCode("a b\\n.md")))
                    return d.RootElement.GetProperty("instructions")[0].GetString() == "a b/n.md"
                        && s.Contains("function global:codex")
                        && s.Contains("^\\s*developer_instructions")
                        && s.Contains("if(-not $env:OPENCODE_CONFIG_CONTENT)")
                        && s.IndexOf('\n') < 0
                        && AgentHint.Text.Contains("--incognito");
            }
        );
    }

    // Asks the filter for a small server on this computer. The answer number, then what the server sent.
    static string Through(Func<System.Net.IPAddress[], bool> fine, string host)
    {
        var site = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        site.Start();
        int port = ((System.Net.IPEndPoint)site.LocalEndpoint).Port;
        var served = System.Threading.Tasks.Task.Run(() =>
        {
            using (var c = site.AcceptTcpClient())
            {
                var b = new byte[5];
                c.GetStream().ReadExactly(b);
                c.GetStream().Write(b);
                c.GetStream().Write(System.Text.Encoding.ASCII.GetBytes(" back"));
            }
        });
        try
        {
            using (var f = new WebFilter(fine))
            using (var me = new System.Net.Sockets.TcpClient("127.0.0.1", f.Port) { ReceiveTimeout = 8000 })
            {
                var s = me.GetStream();
                s.Write(new byte[] { 5, 1, 0 });
                s.ReadExactly(new byte[2]);
                var name = System.Text.Encoding.ASCII.GetBytes(host);
                s.Write(new byte[] { 5, 1, 0, 3, (byte)name.Length });
                s.Write(name);
                s.Write(new[] { (byte)(port >> 8), (byte)port });
                var said = new byte[10];
                s.ReadExactly(said);
                if (said[1] != 0)
                    return said[1].ToString();
                s.Write(System.Text.Encoding.ASCII.GetBytes("hello"));
                return "0" + new StreamReader(s).ReadToEnd();
            }
        }
        finally
        {
            site.Stop();
            try
            {
                served.Wait(1000);
            }
            catch (AggregateException) { } // nobody came
        }
    }
}
