using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.RegularExpressions;

// The words for what an agent does in the preview, for the bar below the page and the label of its cursor.
// The text that it types is never in them.
static class PreviewSteps
{
    const int MaxName = 60;

    static string S(JsonElement r, string k)
    {
        return r.ValueKind == JsonValueKind.Object && r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
    }

    static bool B(JsonElement r, string k)
    {
        return r.ValueKind == JsonValueKind.Object && r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
    }

    public sealed class Finding
    {
        public string what = "",
            where = "";
    }

    const int MaxFindings = 80;

    // The answer of web/preview-audit.js. It comes out of a page, so nothing in it is trusted. null = it cannot be read
    public static List<Finding> Findings(string json, int most, out int width, out int height)
    {
        width = height = 0;
        if (string.IsNullOrEmpty(json) || json.Length > most)
            return null;
        try
        {
            using (var d = JsonDocument.Parse(json))
            {
                var r = d.RootElement;
                if (r.ValueKind != JsonValueKind.Object || !r.TryGetProperty("found", out var all) || all.ValueKind != JsonValueKind.Array)
                    return null;
                if (r.TryGetProperty("w", out var w) && w.ValueKind == JsonValueKind.Number)
                    w.TryGetInt32(out width);
                if (r.TryGetProperty("h", out var h) && h.ValueKind == JsonValueKind.Number)
                    h.TryGetInt32(out height);
                var list = new List<Finding>();
                foreach (var x in all.EnumerateArray())
                    if (list.Count < MaxFindings && S(x, "what").Length > 0)
                        list.Add(new Finding { what = TextClean.Clean(S(x, "what"), 100), where = TextClean.Clean(S(x, "where"), 300) });
                return list;
            }
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // The colour of the user's theme as #rrggbb, or "" for the one of Chilli.
    public static string Colour(string of)
    {
        return Regex.IsMatch(of ?? "", "^#[0-9a-fA-F]{6}\\z") ? of : "";
    }

    // "button=Save" is told as "Save"; a number like e12 or a selector says nothing to a person.
    public static string Target(string by)
    {
        int at = (by ?? "").IndexOf('=');
        if (at <= 0 || by[0] == '[' || by.StartsWith("css=", StringComparison.Ordinal) || by.StartsWith("testid=", StringComparison.Ordinal))
            return "";
        string name = TextClean.Clean(by.Substring(at + 1), MaxName).Trim();
        return name.Length > 0 ? " \"" + name + "\"" : "";
    }

    // ---- The same call as a command, for "chilli-cli preview run" ----

    public const string Secret = "\0"; // before the name of a field with a password
    const int MaxKeptName = 200;

    public static string Quote(string s)
    {
        return Regex.IsMatch(s, @"^[\w#.:/=@%+,-]+\z") && s[0] != '#' && s[0] != '-'
            ? s
            : "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }

    // Names of an element that stay right after a reload, the best one first.
    public static List<string> Names(string role, string name, IList<string> attributes)
    {
        string A(string k)
        {
            for (int i = 0; i + 1 < attributes.Count; i += 2)
                if (attributes[i] == k)
                    return attributes[i + 1];
            return "";
        }
        var all = new List<string>();
        void Add(string s)
        {
            if (s.Length <= MaxKeptName && !s.Contains('\n') && !s.Contains('\r'))
                all.Add(s);
        }
        if (A("data-testid").Length > 0)
            Add("testid=" + A("data-testid"));
        if (Regex.IsMatch(role ?? "", @"^\w+\z") && !string.IsNullOrWhiteSpace(name))
            Add(role.ToLowerInvariant() + "=" + name.Trim());
        if (Regex.IsMatch(A("id"), @"^[A-Za-z][\w-]*\z"))
            Add("#" + A("id"));
        if (Regex.IsMatch(A("name"), @"^[\w.-]+\z"))
            Add("[name=\"" + A("name") + "\"]");
        return all;
    }

    // names: what an element of the call is called after a reload. A step that cannot be kept becomes a remark.
    public static List<string> Commands(string t, JsonElement r, Dictionary<string, string> names)
    {
        var all = new List<string>();
        string call = t.Substring(t.IndexOf('.') + 1);
        bool secret = false;
        string By(string k, JsonElement of)
        {
            if (!names.TryGetValue(S(of, k), out string name))
                return null; // it could be a password
            secret = name.StartsWith(Secret, StringComparison.Ordinal);
            name = secret ? name.Substring(Secret.Length) : name;
            return name.Length == 0 || PreviewInput.Ref(name) > 0 ? null : Quote(name);
        }
        string N(string k)
        {
            return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetRawText() : "0";
        }
        void Add(string line, bool good = true)
        {
            all.Add(good && !line.Contains('\n') && !line.Contains('\r') ? line : "# not kept: " + call);
        }
        void Type(string by, string text, string more)
        {
            if (secret)
                all.Add("handover \"Please type the password, then click Done\"");
            else
                Add("type " + by + " " + Quote(text) + more, by != null && !text.StartsWith("--", StringComparison.Ordinal));
        }
        string on;
        switch (call)
        {
            case "open":
                Add("open " + Quote(PreviewRedact.Url(S(r, "url"))));
                break;
            case "reload":
            case "back":
            case "forward":
                Add(call);
                break;
            case "click":
                on = By("ref", r);
                Add(
                    "click "
                        + on
                        + (B(r, "triple") ? " --triple" : B(r, "double") ? " --double" : "")
                        + (S(r, "button") == "right" ? " --right" : S(r, "button") == "middle" ? " --middle" : "")
                        + (S(r, "mods").Length > 0 ? " --with " + Quote(S(r, "mods")) : ""),
                    on != null
                );
                break;
            case "hover":
                on = By("ref", r);
                Add("hover " + on, on != null);
                break;
            case "check":
                on = By("ref", r);
                Add((B(r, "off") ? "uncheck " : "check ") + on, on != null);
                break;
            case "select":
                on = By("ref", r);
                Add("select " + on + " " + Quote(S(r, "text")), on != null);
                break;
            case "type":
                on = By("ref", r);
                Type(on, S(r, "text"), (B(r, "append") ? " --append" : "") + (B(r, "slowly") ? " --slowly" : "") + (B(r, "enter") ? " --enter" : ""));
                break;
            case "fill":
                foreach (var x in r.GetProperty("fields").EnumerateArray())
                {
                    on = By("ref", x);
                    // a name with "=" could be cut at another place
                    if (secret || on != null && Bare(on).IndexOf('=') != Bare(on).LastIndexOf('='))
                        Type(on, S(x, "text"), "");
                    else
                        Add("fill " + Quote(Bare(on) + "=" + S(x, "text")), on != null);
                }
                break;
            case "key":
                // single letters could be a password
                string key = S(r, "key");
                Add("key " + Quote(key), key.Length > 1 && !Regex.IsMatch(key, @"^(shift\+)?(.|space)\z", RegexOptions.IgnoreCase));
                break;
            case "scroll":
                on = S(r, "ref").Length > 0 ? By("ref", r) : N("by");
                Add("scroll " + on, on != null);
                break;
            case "drag":
                on = By("ref", r);
                string to = S(r, "to").Length > 0 ? By("to", r) : N("dx") + "," + N("dy");
                Add("drag " + on + " " + to, on != null && to != null);
                break;
            case "mouse":
            case "upload":
            case "drop":
            case "hold":
            case "dialog":
                Add("", false);
                break;
        }
        return all;
    }

    // Without the quotes of Quote
    static string Bare(string quoted)
    {
        return quoted == null || quoted[0] != '"' ? quoted
            : quoted.Substring(1, quoted.Length - 2).Replace("\\\"", "\"").Replace("\\\\", "\\");
    }

    static string Host(string url)
    {
        url = (url ?? "").Trim();
        if (!url.Contains("://"))
            url = "http://" + url;
        return Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Host.Length > 0 ? " " + TextClean.Clean(u.Host, MaxName) : " a page";
    }

    // What the label of the cursor says
    public static string Short(string t, JsonElement r)
    {
        string say = Say(t, r);
        int cut = say.IndexOf(' ');
        return t == "preview.say" ? say
            : cut > 0 ? say.Substring(0, cut)
            : say;
    }

    // "" = nothing worth a line
    public static string Say(string t, JsonElement r)
    {
        switch (t)
        {
            case "preview.video":
                return S(r, "do") == "start" ? "Recording" : "";
            case "preview.say":
                return TextClean.Clean(S(r, "text"), 120).Trim();
            case "preview.open":
                return "Opening" + Host(S(r, "url"));
            case "preview.reload":
                return "Reloading the page";
            case "preview.back":
                return "Going back";
            case "preview.forward":
                return "Going forward";
            case "preview.text":
                return "Reading the page";
            case "preview.screenshot":
                return "Looking at the page";
            case "preview.pdf":
                return "Saving the page as PDF";
            case "preview.console":
            case "preview.network":
                return "Checking for errors";
            case "preview.wait":
                return "Waiting for the page";
            case "preview.verify":
            case "preview.audit":
                return "Checking the page";
            case "preview.click":
                return (B(r, "double") || B(r, "triple") ? "Double-clicking" : S(r, "button") == "right" ? "Right-clicking" : "Clicking") + Target(S(r, "ref"));
            case "preview.hover":
                return "Pointing" + (Target(S(r, "ref")) is string p && p.Length > 0 ? " at" + p : "");
            case "preview.type":
                return "Typing" + (Target(S(r, "ref")) is string f && f.Length > 0 ? " into" + f : "");
            case "preview.fill":
                return "Filling in the form";
            case "preview.check":
                return (B(r, "off") ? "Unticking" : "Ticking") + Target(S(r, "ref"));
            case "preview.select":
                return "Choosing an entry";
            case "preview.key":
            case "preview.hold":
                return "Pressing a key";
            case "preview.scroll":
                return "Scrolling";
            case "preview.drag":
                return "Dragging" + Target(S(r, "ref"));
            case "preview.upload":
            case "preview.drop":
                return "Adding a file";
            case "preview.mouse":
                switch (S(r, "do"))
                {
                    case "drag":
                        return "Dragging";
                    case "wheel":
                        return "Scrolling";
                    case "click":
                        return "Clicking";
                    default:
                        return "Moving the mouse";
                }
            case "preview.dialog":
                return "Answering the page";
            case "preview.eval":
                return "Running a script";
            case "preview.emulate":
                return "Changing the view";
            default:
                return "";
        }
    }
}
