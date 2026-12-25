using System;
using System.Text.Json;

// A part of the page that the user picked in the preview (web/preview-pick.js), to ask an agent about it.
// All of it is text of a page: it is shortened, control characters go, and nothing acts on it. Used on both systems.
sealed class PreviewPick
{
    public const int MaxJson = 20000,
        Margin = 24, // what the picture shows around the element
        KeepPictures = 40,
        KeepMinutes = 24 * 60; // the agent may look at it later, when it is done with something else

    public string element { get; private set; }
    public string selector { get; private set; }
    public string inside { get; private set; }
    public string text { get; private set; }
    public string name { get; private set; }
    public string styles { get; private set; }
    public string html { get; private set; }
    public int x { get; private set; }
    public int y { get; private set; }
    public int w { get; private set; }
    public int h { get; private set; }
    public int vw { get; private set; }
    public int vh { get; private set; }

    // null: nothing was picked, or it is not what the script sends
    public static PreviewPick Read(string json)
    {
        if (string.IsNullOrEmpty(json) || json.Length > MaxJson)
            return null;
        try
        {
            using (var d = JsonDocument.Parse(json))
            {
                var r = d.RootElement;
                string S(string key, int max)
                {
                    return r.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String
                        ? TextClean.Clean(v.GetString(), max)
                        : "";
                }
                int N(string key)
                {
                    return
                        r.TryGetProperty(key, out var v)
                        && v.ValueKind == JsonValueKind.Number
                        && v.TryGetDouble(out double n)
                        && double.IsFinite(n)
                        ? (int)Math.Round(Math.Clamp(n, -1e6, 1e6))
                        : 0;
                }
                var p = new PreviewPick
                {
                    element = S("element", 200),
                    selector = S("selector", 500),
                    inside = S("inside", 500),
                    text = S("text", 300),
                    name = S("name", 200),
                    styles = S("styles", 1500),
                    html = S("html", 1600),
                    x = N("x"),
                    y = N("y"),
                    w = N("w"),
                    h = N("h"),
                    vw = N("vw"),
                    vh = N("vh"),
                };
                return p.element.Length > 0 && p.vw > 0 && p.vh > 0 ? p : null;
            }
        }
        catch (Exception e) when (e is JsonException || e is InvalidOperationException)
        {
            return null;
        }
    }

    // The part of a picture of the visible page, width × height, that shows the element. Null when it is out of sight.
    public (int x, int y, int w, int h)? Area(double width, double height)
    {
        double k = width / vw;
        int l = (int)Math.Max(0, Math.Floor((x - Margin) * k)),
            t = (int)Math.Max(0, Math.Floor((y - Margin) * k)),
            r = (int)Math.Min(width, Math.Ceiling((x + w + Margin) * k)),
            b = (int)Math.Min(height, Math.Ceiling((y + h + Margin) * k));
        return r - l >= 8 && b - t >= 8 ? (l, t, r - l, b - t) : null;
    }
}
