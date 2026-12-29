using System;
using System.Collections.Generic;
using System.Text.Json;

// The parts of clicking and typing in the preview that need no web view: which keys an agent may press, which elements get
// a number, and where to click. The work itself is in app/PreviewActions.cs.
static class PreviewInput
{
    public const int MaxText = 4000,
        MaxScroll = 20000;

    static readonly HashSet<string> Roles = new HashSet<string>(StringComparer.Ordinal)
    {
        "button",
        "link",
        "textbox",
        "searchbox",
        "combobox",
        "listbox",
        "option",
        "checkbox",
        "radio",
        "switch",
        "slider",
        "spinbutton",
        "tab",
        "menuitem",
        "menuitemcheckbox",
        "menuitemradio",
        "treeitem",
        "DisclosureTriangle",
        "PopUpButton",
        "ColorWell",
        "Date",
        "DateTime",
    };

    // Gets an element with this role a number in the text of the page?
    public static bool Usable(string role)
    {
        return Roles.Contains(role);
    }

    public sealed class Key
    {
        public string Name,
            Code,
            Text = "";
        public int Vk;
    }

    static Key K(string name, int vk, string text = "", string code = null)
    {
        return new Key
        {
            Name = name,
            Code = code ?? name,
            Vk = vk,
            Text = text,
        };
    }

    // Only keys that move, confirm or delete. No shortcuts: they could reach the browser instead of the page.
    static readonly Dictionary<string, Key> Keys = new Dictionary<string, Key>(StringComparer.OrdinalIgnoreCase)
    {
        ["enter"] = K("Enter", 13, "\r"),
        ["tab"] = K("Tab", 9),
        ["escape"] = K("Escape", 27),
        ["esc"] = K("Escape", 27),
        ["space"] = K(" ", 32, " ", "Space"),
        ["backspace"] = K("Backspace", 8),
        ["delete"] = K("Delete", 46),
        ["up"] = K("ArrowUp", 38),
        ["down"] = K("ArrowDown", 40),
        ["left"] = K("ArrowLeft", 37),
        ["right"] = K("ArrowRight", 39),
        ["home"] = K("Home", 36),
        ["end"] = K("End", 35),
        ["pageup"] = K("PageUp", 33),
        ["pagedown"] = K("PageDown", 34),
    };

    public static Key Find(string name)
    {
        return name != null && Keys.TryGetValue(name, out var k) ? k : null;
    }

    public const string KeyNames = "enter, tab, escape, space, backspace, delete, up, down, left, right, home, end, pageup, pagedown";

    // "e12" is the element with the number 12. 0 = not a reference.
    public static int Ref(string text)
    {
        return
            text != null
            && text.Length > 1
            && text[0] == 'e'
            && int.TryParse(text.AsSpan(1), System.Globalization.NumberStyles.None, null, out int n)
            && n > 0
            ? n
            : 0;
    }

    // Text without control characters. A line break is allowed, because a text area has them.
    public static string Text(string raw)
    {
        if (raw == null || raw.Length > MaxText)
            return null;
        raw = raw.Replace("\r\n", "\n");
        foreach (char c in raw)
            if (char.IsControl(c) && c != '\n')
                return null;
        return raw;
    }

    // Is hit this element or something in it? node: the answer of DOM.describeNode with everything below.
    public static bool Holds(string node, int hit)
    {
        using (var d = JsonDocument.Parse(node, new JsonDocumentOptions { MaxDepth = 512 }))
            return hit > 0 && d.RootElement.TryGetProperty("node", out var n) && Holds(n, hit);
    }

    static bool Holds(JsonElement n, int hit)
    {
        if (n.TryGetProperty("backendNodeId", out var id) && id.TryGetInt32(out int x) && x == hit)
            return true;
        foreach (string list in new[] { "children", "shadowRoots", "pseudoElements" })
            if (n.TryGetProperty(list, out var below) && below.ValueKind == JsonValueKind.Array)
                foreach (var y in below.EnumerateArray())
                    if (Holds(y, hit))
                        return true;
        return false;
    }

    public sealed class Choice
    {
        public string Label;
        public bool Off;
    }

    // The entries of a dropdown (the answer of DOM.describeNode with everything below). Null when it is none of the browser's own.
    public static List<Choice> Choices(string node)
    {
        using (var d = JsonDocument.Parse(node, new JsonDocumentOptions { MaxDepth = 512 }))
        {
            if (!d.RootElement.TryGetProperty("node", out var n) || Name(n) != "SELECT")
                return null;
            var all = new List<Choice>();
            Choices(n, false, all);
            return all;
        }
    }

    static string Name(JsonElement n)
    {
        return n.TryGetProperty("nodeName", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
    }

    static void Choices(JsonElement n, bool off, List<Choice> all)
    {
        if (!n.TryGetProperty("children", out var below) || below.ValueKind != JsonValueKind.Array)
            return;
        foreach (var x in below.EnumerateArray())
        {
            string label = null;
            bool dead = off;
            if (x.TryGetProperty("attributes", out var a) && a.ValueKind == JsonValueKind.Array)
                for (int i = 0; i + 1 < a.GetArrayLength(); i += 2)
                    if (a[i].GetString() == "disabled")
                        dead = true;
                    else if (a[i].GetString() == "label")
                        label = a[i + 1].GetString();
            if (Name(x) == "OPTION")
            {
                string own = "";
                if (x.TryGetProperty("children", out var words) && words.ValueKind == JsonValueKind.Array)
                    foreach (var w in words.EnumerateArray())
                        if (Name(w) == "#text" && w.TryGetProperty("nodeValue", out var v))
                            own += v.GetString();
                all.Add(new Choice { Label = OneLine(string.IsNullOrEmpty(label) ? own : label), Off = dead });
            }
            else
                Choices(x, dead, all);
        }
    }

    static string OneLine(string s)
    {
        return string.Join(" ", s.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
    }

    // How often "down" is pressed from the first entry to reach this one; entries that are off are jumped over. -1: not there or off.
    public static int Steps(List<Choice> all, string label)
    {
        label = OneLine(label ?? "");
        foreach (var how in new[] { StringComparison.Ordinal, StringComparison.OrdinalIgnoreCase })
        {
            int n = 0;
            foreach (var x in all)
            {
                if (x.Off)
                    continue;
                if (string.Equals(x.Label, label, how))
                    return n;
                n++;
            }
        }
        return -1;
    }

    // How many pixels of a PNG stand for one point of a page that is "points" wide. 0 = not known
    public static double PngScale(byte[] png, int points)
    {
        if (png == null || png.Length < 24 || points <= 0 || png[0] != 0x89 || png[1] != 'P')
            return 0;
        return (double)System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)) / points;
    }

    // The width that the picture shows: the page's own, and beside it the bar for scrolling (inner = innerWidth of the page).
    // The page can say anything there, so only a number that a bar explains counts
    public static int ShownWidth(int client, double inner)
    {
        const int WidestBar = 40;
        return inner > client && inner <= client + WidestBar ? (int)Math.Round(inner) : client;
    }

    // A place that an agent reads from the picture is not the place for a click, with a scaled display or a zoomed page
    public static string ScaleNote(double scale)
    {
        return scale <= 0 || Math.Abs(scale - 1) < 0.005
            ? null
            : "1 point of the page is "
                + scale.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)
                + " pixels of this picture. Divide by that for mouse click X Y";
    }

    // The middle of the first part of the element that has a size (the answer of DOM.getContentQuads). Null when it has none.
    public static double[] Middle(string quads)
    {
        var b = Bounds(quads);
        return b == null ? null : new[] { b[0] + b[2] / 2, b[1] + b[3] / 2 };
    }

    // The same as left, top, width and height.
    public static double[] Bounds(string quads)
    {
        using (var d = JsonDocument.Parse(quads))
        {
            if (!d.RootElement.TryGetProperty("quads", out var list) || list.ValueKind != JsonValueKind.Array)
                return null;
            foreach (var q in list.EnumerateArray())
            {
                if (q.ValueKind != JsonValueKind.Array || q.GetArrayLength() != 8)
                    continue;
                double minX = double.MaxValue,
                    maxX = double.MinValue,
                    minY = double.MaxValue,
                    maxY = double.MinValue;
                for (int i = 0; i < 8; i += 2)
                {
                    double px = q[i].GetDouble(),
                        py = q[i + 1].GetDouble();
                    minX = Math.Min(minX, px);
                    maxX = Math.Max(maxX, px);
                    minY = Math.Min(minY, py);
                    maxY = Math.Max(maxY, py);
                }
                if (maxX - minX >= 1 && maxY - minY >= 1)
                    return new[] { minX, minY, maxX - minX, maxY - minY };
            }
            return null;
        }
    }
}
