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

    // The name of the agent as the window knows it, or "AI".
    public static string Who(string name)
    {
        name = TextClean.Clean(name ?? "", 24).Trim();
        return name.Length > 0 ? name : "AI";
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
                return (B(r, "double") ? "Double-clicking" : S(r, "button") == "right" ? "Right-clicking" : "Clicking") + Target(S(r, "ref"));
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
