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

    // The middle of the first part of the element that has a size (the answer of DOM.getContentQuads). Null when it has none.
    public static double[] Middle(string quads)
    {
        using (var d = JsonDocument.Parse(quads))
        {
            if (!d.RootElement.TryGetProperty("quads", out var list) || list.ValueKind != JsonValueKind.Array)
                return null;
            foreach (var q in list.EnumerateArray())
            {
                if (q.ValueKind != JsonValueKind.Array || q.GetArrayLength() != 8)
                    continue;
                double x = 0,
                    y = 0,
                    minX = double.MaxValue,
                    maxX = double.MinValue,
                    minY = double.MaxValue,
                    maxY = double.MinValue;
                for (int i = 0; i < 8; i += 2)
                {
                    double px = q[i].GetDouble(),
                        py = q[i + 1].GetDouble();
                    x += px / 4;
                    y += py / 4;
                    minX = Math.Min(minX, px);
                    maxX = Math.Max(maxX, px);
                    minY = Math.Min(minY, py);
                    maxY = Math.Max(maxY, py);
                }
                if (maxX - minX >= 1 && maxY - minY >= 1)
                    return new[] { x, y };
            }
            return null;
        }
    }
}
