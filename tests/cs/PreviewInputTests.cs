using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

// Agents and the preview: app/PreviewInput.cs, the numbers in the text of a page, and chilli-cli preview (tools/chilli-cli).
static class PreviewInputTests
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

    static string Step(string t, string json)
    {
        using (var d = JsonDocument.Parse(json))
            return PreviewSteps.Say(t, d.RootElement);
    }

    public static void Run(string dir, Action<string, Func<bool>> T)
    {
        T(
            "the steps for the user: plain words, never what is typed",
            () =>
                Step("preview.click", "{\"ref\":\"button=Save\"}") == "Clicking \"Save\""
                && Step("preview.click", "{\"ref\":\"e12\",\"button\":\"right\"}") == "Right-clicking"
                && Step("preview.click", "{\"ref\":\"css=nav a\"}") == "Clicking"
                && Step("preview.type", "{\"ref\":\"text=Password\",\"text\":\"geheim\"}") == "Typing into \"Password\""
                && !Step("preview.fill", "{\"fields\":[{\"ref\":\"#a\",\"text\":\"geheim\"}]}").Contains("geheim")
                && Step("preview.open", "{\"url\":\"https://example.org/a?token=geheim\"}") == "Opening example.org"
                && Step("preview.state", "{}") == ""
        );
        T(
            "the steps hold for wrong input too",
            () => Step("preview.click", "{\"ref\":7}") == "Clicking" && Step("preview.open", "{}").Length > 0 && Step("preview.say", "{}") == ""
        );
        T(
            "only a plain colour gets into the page",
            () =>
                PreviewSteps.Colour("#cf3f29") == "#cf3f29"
                && new[] { null, "", "red", "#fff", "#cf3f29\n", "#cf3f29;x" }.All(x => PreviewSteps.Colour(x) == "")
        );
        T(
            "an audit is read, whatever the page answers",
            () =>
            {
                var a = PreviewSteps.Findings("{\"w\":390,\"h\":844,\"found\":[{\"what\":\"x\",\"where\":\"a\\u001bb\"},{\"where\":1},7]}", 9999, out int w, out int h);
                return a.Count == 1
                    && w == 390
                    && h == 844
                    && !a[0].where.Contains('\u001b')
                    && new[] { null, "", "[]", "7", "{", "{\"found\":1}" }.All(x => PreviewSteps.Findings(x, 9999, out _, out _) == null)
                    && PreviewSteps.Findings("{\"found\":[]}", 5, out _, out _) == null;
            }
        );
        T(
            "handover, say and audit",
            () =>
                (string)Parse("handover", "Please sign in")["text"] == "Please sign in"
                && Parse("handover", "--wait").ContainsKey("wait")
                && Parse("handover", "--end").ContainsKey("end")
                && Wrong("handover")
                && Wrong("say")
                && Show("audit", "{\"ok\":true,\"url\":\"http://localhost/\",\"width\":390,\"height\":844,\"found\":[{\"what\":\"sticks out\",\"where\":\"div\"}]}")
                    .Contains("- sticks out: div")
                && Show("handover", "{\"ok\":true,\"done\":true}").Contains("done")
        );
        T(
            "element numbers",
            () =>
                PreviewInput.Ref("e12") == 12
                && new[] { null, "", "e", "12", "e0", "e-1", "e1x", "E12", "e99999999999" }.All(x => PreviewInput.Ref(x) == 0)
        );
        T(
            "keys: only the listed ones",
            () =>
                PreviewInput.KeyNames.Split(", ").All(k => PreviewInput.Find(k) != null)
                && new[] { null, "", "a", "f5", "f12", "ctrl+w", "alt" }.All(k => PreviewInput.Find(k) == null)
        );
        T(
            "text: no control characters, a limit",
            () =>
                PreviewInput.Text("Grüße\r\nzwei") == "Grüße\nzwei"
                && PreviewInput.Text("a\u001b[b") == null
                && PreviewInput.Text("a\tb") == null
                && PreviewInput.Text(null) == null
                && PreviewInput.Text(new string('x', PreviewInput.MaxText + 1)) == null
        );
        T(
            "where to click: the middle of the first part with a size",
            () =>
                PreviewInput.Middle("{\"quads\":[[5,5,5,5,5,5,5,5],[10,20,30,20,30,40,10,40]]}").SequenceEqual(new double[] { 20, 30 })
                && PreviewInput.Middle("{\"quads\":[]}") == null
                && PreviewInput.Middle("{}") == null
        );
        T(
            "click: what is hit must be the element or in it",
            () =>
            {
                const string n =
                    "{\"node\":{\"backendNodeId\":5,\"children\":[{\"backendNodeId\":6,\"shadowRoots\":[{\"backendNodeId\":7}]}]}}";
                return PreviewInput.Holds(n, 5)
                    && PreviewInput.Holds(n, 7)
                    && !PreviewInput.Holds(n, 8)
                    && !PreviewInput.Holds(n, 0)
                    && !PreviewInput.Holds("{}", 5);
            }
        );
        T(
            "a yes counts for one session",
            () =>
            {
                var y = new PreviewYes();
                bool off = !y.Sees(1) && !y.Acts(1);
                y.Set(1, true, true);
                bool one = y.Sees(1) && y.Acts(1) && !y.Sees(2) && !y.Acts(2);
                y.Set(1, true, false);
                one &= y.Sees(1) && !y.Acts(1);
                y.Forget(1);
                return off && one && !y.Sees(1);
            }
        );
        T(
            "the whole browser: only with looking and acting, for one session, and it ends",
            () =>
            {
                var y = new PreviewYes { Start = true };
                bool off = !y.Web(1);
                y.Set(1, true, true, true);
                bool on = y.Web(1) && y.Sees(1) && y.Acts(1) && !y.Web(2);
                y.Set(1, true, false, true);
                bool less = !y.Web(1) && y.Sees(1);
                y.Set(1, true, true, true);
                y.Set(1, false, false);
                less &= !y.Web(1) && !y.Sees(1);
                y.Set(1, true, true, true);
                y.Forget(1);
                return off && on && less && !y.Web(1) && !y.Acts(1);
            }
        );
        T(
            "always: every session, but what was chosen in a session comes first; a broken file is a no",
            () =>
            {
                var y = new PreviewYes { Always = true };
                bool ok = y.Web(1) && y.Acts(1) && y.Sees(1);
                y.Set(1, true, false);
                ok &= y.Sees(1) && !y.Acts(1) && !y.Web(1) && y.Web(2);
                y.Set(1, false, false);
                ok &= !y.Sees(1) && !y.Acts(1) && !y.Web(1);
                y.Forget(1);
                ok &= y.Web(1);
                y.Always = false;
                ok &= !y.Web(1) && !y.Sees(1);
                string f = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "chilli-always-" + Environment.ProcessId, "a.json");
                ok &= !PreviewAlways.Read(f) && PreviewAlways.Write(f, true) && PreviewAlways.Read(f);
                ok &= PreviewAlways.Write(f, false) && !PreviewAlways.Read(f);
                System.IO.File.WriteAllText(f, "{\"always\":\"true\"");
                return ok && !PreviewAlways.Read(f);
            }
        );
        T(
            "what counts as a website: nothing of this PC, its network or the allowed hosts",
            () =>
            {
                var allow = PreviewUrl.CleanAllow(new List<object> { "dev.test" });
                return PreviewUrl.IsWebsite("https://example.com/", allow)
                    && !PreviewUrl.IsWebsite("http://localhost:3000/", allow)
                    && !PreviewUrl.IsWebsite("http://dev.test/", allow)
                    && !PreviewUrl.IsWebsite("http://192.168.1.5/", allow)
                    && !PreviewUrl.IsWebsite("http://169.254.169.254/", allow)
                    && !PreviewUrl.IsWebsite("http://[::1]:3000/", allow)
                    && !PreviewUrl.IsWebsite("file:///C:/x.html", allow)
                    && !PreviewUrl.IsWebsite("javascript:alert(1)", allow)
                    && !PreviewUrl.IsWebsite("chrome://settings", allow);
            }
        );
        T(
            "chilli-cli: websites and tabs",
            () =>
                PreviewCli.Address("example.org") == "https://example.org"
                && PreviewCli.Address("example.com/a?b=http") == "https://example.com/a?b=http"
                && PreviewCli.Address("[::1]:3000") == "http://[::1]:3000"
                && PreviewCli.Address("localhost.example.com") == "https://localhost.example.com"
                && (string)Parse("tab", "new", "example.com")["url"] == "https://example.com"
                && (string)Parse("tab", "2")["do"] == "pick"
                && (int)Parse("tab", "close", "3")["tab"] == 3
                && !Parse("tab", "close").ContainsKey("tab")
                && (string)Parse("tabs")["t"] == "preview.tabs"
        );
        T(
            "config.json: agents look from the start, never act, and a no counts",
            () =>
            {
                var y = new PreviewYes { Start = true };
                bool all = y.Sees(1) && !y.Acts(1);
                y.Set(1, false, false);
                return all && !y.Sees(1) && y.Sees(2);
            }
        );
        const string tree =
            "{\"nodes\":[{\"nodeId\":\"1\",\"role\":{\"value\":\"RootWebArea\"},\"name\":{\"value\":\"Shop\"},\"backendDOMNodeId\":2,\"childIds\":[\"3\",\"4\",\"5\"]},"
            + "{\"nodeId\":\"3\",\"parentId\":\"1\",\"role\":{\"value\":\"button\"},\"name\":{\"value\":\"Pay [e99]\"},\"backendDOMNodeId\":7},"
            + "{\"nodeId\":\"4\",\"parentId\":\"1\",\"role\":{\"value\":\"heading\"},\"name\":{\"value\":\"Cart\"},\"backendDOMNodeId\":8},"
            + "{\"nodeId\":\"5\",\"parentId\":\"1\",\"role\":{\"value\":\"textbox\"},\"name\":{\"value\":\"\"},\"backendDOMNodeId\":9}]}";
        T(
            "text of a page: numbers only on what can be used",
            () =>
            {
                var refs = new List<int>();
                string s = PreviewAx.Outline(tree, 10000, refs);
                return s == "- RootWebArea: Shop\n  - button: Pay [ e99] [e7]\n  - heading: Cart\n  - textbox [e9]\n"
                    && refs.SequenceEqual(new[] { 7, 9 });
            }
        );
        T("text of a page: no numbers when nobody asks", () => !PreviewAx.Outline(tree, 10000).Contains("[e7]"));

        T("cli: help", () => Parse("help") == null && Parse() == null);
        T(
            "cli: addresses",
            () =>
                PreviewCli.Address("5173") == "http://localhost:5173/"
                && PreviewCli.Address("localhost:3000/cart") == "http://localhost:3000/cart"
                && PreviewCli.Address("https://localhost/") == "https://localhost/"
                && (string)Parse("open", "5173")["url"] == "http://localhost:5173/"
        );
        T(
            "a picture says when its pixels are not the points of the page",
            () =>
            {
                var png = new byte[24];
                new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }.CopyTo(png, 0);
                (png[18], png[19]) = (4, 86); // 1110 wide
                return PreviewInput.ScaleNote(PreviewInput.PngScale(png, 1000)).Contains(" 1.11 pixels")
                    && PreviewInput.ScaleNote(PreviewInput.PngScale(png, 1110)) == null
                    && PreviewInput.PngScale(new byte[3], 10) == 0
                    && PreviewInput.PngScale(png, 0) == 0
                    && PreviewInput.ScaleNote(1189 / 1440.0).Contains(" 0.826 pixels")
                    && PreviewInput.ScaleNote(1.01) != null;
            }
        );
        T(
            "the bar for scrolling is part of the picture, other numbers of the page do not count",
            () =>
                PreviewInput.ShownWidth(1425, 1440) == 1440
                && PreviewInput.ShownWidth(1440, 1440) == 1440
                && PreviewInput.ShownWidth(1440, 9000) == 1440
                && PreviewInput.ShownWidth(1440, 3) == 1440
                && PreviewInput.ShownWidth(1440, double.NaN) == 1440
        );
        T(
            "cli: screenshot sizes",
            () =>
                (int)Parse("screenshot", "--width", "phone")["width"] == 400
                && (int)Parse("screenshot", "--width", "777", "--full-page")["width"] == 777
                && !Parse("screenshot").ContainsKey("width")
                && Wrong("screenshot", "--width", "20")
                && Wrong("screenshot", "--width")
        );
        T(
            "dropdown: entries, what is off, and how far down one is",
            () =>
            {
                string O(string text, string attributes = "")
                {
                    return "{\"nodeName\":\"OPTION\",\"attributes\":["
                        + attributes
                        + "],\"children\":[{\"nodeName\":\"#text\",\"nodeValue\":\""
                        + text
                        + "\"}]}";
                }
                var all = PreviewInput.Choices(
                    "{\"node\":{\"nodeName\":\"SELECT\",\"children\":["
                        + O(" Red ")
                        + ","
                        + O("Grey", "\"disabled\",\"\"")
                        + ",{\"nodeName\":\"OPTGROUP\",\"attributes\":[\"label\",\"x\"],\"children\":["
                        + O("Blue  sky")
                        + ","
                        + O("zz", "\"label\",\"Lab\"")
                        + "]}]}}"
                );
                return all.Count == 4
                    && PreviewInput.Steps(all, "red") == 0
                    && PreviewInput.Steps(all, "Grey") == -1
                    && PreviewInput.Steps(all, "Blue sky") == 1
                    && PreviewInput.Steps(all, "Lab") == 2
                    && PreviewInput.Steps(all, "no") == -1
                    && PreviewInput.Choices("{\"node\":{\"nodeName\":\"DIV\"}}") == null;
            }
        );
        T(
            "cli: hover, select, drag, size, wait",
            () =>
                (string)Parse("hover", "e4")["ref"] == "e4"
                && (string)Parse("select", "e4", "Blue sky")["text"] == "Blue sky"
                && (string)Parse("drag", "e4", "e5")["to"] == "e5"
                && (int)Parse("drag", "e4", "-10,20")["dx"] == -10
                && (int)Parse("drag", "e4", "-10,20")["dy"] == 20
                && Wrong("drag", "e4")
                && (string)Parse("size", "phone")["size"] == "phone"
                && (int)Parse("size", "1024x768")["h"] == 768
                && (string)Parse("size", "1024x768")["size"] == "custom"
                && Wrong("size", "10x10")
                && (int)Parse("wait", "Saved", "--timeout", "5")["ms"] == 5000
                && (bool)Parse("wait", "Saving", "--gone")["gone"]
                && Wrong("wait", "x", "--timeout", "60")
                && (string)Parse("click", "e4", "--right")["button"] == "right"
                && (bool)Parse("click", "e4", "--double")["double"]
        );
        T(
            "cli: click, type, key, scroll",
            () =>
            {
                var t = Parse("type", "e4", "two words", "--enter");
                return (string)Parse("click", "e4")["ref"] == "e4"
                    && (string)t["ref"] == "e4"
                    && (string)t["text"] == "two words"
                    && (bool)t["enter"]
                    && !t.ContainsKey("append")
                    && (string)Parse("key", "tab")["key"] == "tab"
                    && (int)Parse("scroll", "up")["by"] == -600
                    && (int)Parse("scroll", "-50")["by"] == -50;
            }
        );
        T(
            "cli: wrong use",
            () =>
                Wrong("eval", "1+1", "e1", "more")
                && Wrong("click")
                && Wrong("type", "e1")
                && Wrong("open", "a", "b")
                && Wrong("scroll", "far")
                && Wrong("state", "--session", "x")
        );
        T("cli: another session is only named, the window decides", () => (int)Parse("state", "--session", "4")["session"] == 4);
        T(
            "cli: answers",
            () =>
                Show("text", "{\"ok\":true,\"url\":\"http://localhost/\",\"text\":\"- a\\n  - b\\u001b[31m\\n\"}")
                    == "http://localhost/\n- a\n  - b?[31m"
                && Show("screenshot", "{\"ok\":true,\"path\":\"/x/a.png\"}") == "/x/a.png"
                && Show("click", "{\"ok\":true,\"url\":\"u\",\"navigated\":true}") == "u\nthe page changed"
                && Show("state", "{\"ok\":true,\"open\":false}") == "no preview is open"
        );
        T(
            "cli: refusals keep their word, strange ones do not",
            () =>
                Show("click", "{\"ok\":false,\"error\":\"off\",\"code\":\"disabled\"}") == "disabled"
                && UiCli.ExitFor("disabled") == 3
                && Show("click", "{\"ok\":false,\"error\":\"x\",\"code\":\"A B\"}") == "failed"
                && Show("click", "nonsense") == "bad_response"
        );
    }
}
