using System;
using System.Collections.Generic;
using System.Text.Json;

// The layout of split panes, as it is stored in tabs.json on the first tab of a view. The page sends it, and only
// this shape is kept: a leaf is a session id, a split is {"d": "h"|"v", "r": [shares], "c": [children]}. Nothing
// about folders or commands, so a restored pane starts like any other tab.
static class PaneLayout
{
    public const int MaxPanes = 9,
        MaxDepth = 6,
        MaxChildren = 16,
        MaxJson = 4096;
    const double MinShare = 0.02;

    public static object Clean(JsonElement e)
    {
        try
        {
            var seen = new HashSet<int>();
            object o = Walk(e, 0, seen);
            if (o == null || seen.Count < 2)
                return null;
            // "z" on the top = the zoomed pane of this view
            if (
                o is Dictionary<string, object> root
                && e.ValueKind == JsonValueKind.Object
                && e.TryGetProperty("z", out var zv)
                && zv.ValueKind == JsonValueKind.Number
                && zv.TryGetInt32(out int z)
                && seen.Contains(z)
            )
                root["z"] = z;
            if (JsonSerializer.Serialize(o).Length > MaxJson)
                return null;
            return o;
        }
        catch
        {
            return null;
        }
    }

    static object Walk(JsonElement e, int depth, HashSet<int> seen)
    {
        if (depth > MaxDepth)
            return null;
        if (e.ValueKind == JsonValueKind.Number)
        {
            if (!e.TryGetInt32(out int id) || id <= 0 || seen.Contains(id) || seen.Count >= MaxPanes)
                return null;
            seen.Add(id);
            return id;
        }
        if (e.ValueKind != JsonValueKind.Object)
            return null;
        if (!e.TryGetProperty("d", out var dv) || dv.ValueKind != JsonValueKind.String)
            return null;
        string d = dv.GetString();
        if (d != "h" && d != "v")
            return null;
        if (!e.TryGetProperty("c", out var cv) || cv.ValueKind != JsonValueKind.Array || cv.GetArrayLength() > MaxChildren)
            return null;
        var rs = new List<double>();
        if (e.TryGetProperty("r", out var rv) && rv.ValueKind == JsonValueKind.Array)
            foreach (var x in rv.EnumerateArray())
                rs.Add(x.ValueKind == JsonValueKind.Number && x.TryGetDouble(out double v) ? v : double.NaN);
        int total = cv.GetArrayLength(),
            i = 0;
        var kids = new List<object>();
        var shares = new List<double>();
        foreach (var k in cv.EnumerateArray())
        {
            object c = Walk(k, depth + 1, seen);
            if (c != null)
            {
                double v = i < rs.Count ? rs[i] : double.NaN;
                kids.Add(c);
                shares.Add(double.IsFinite(v) && v > MinShare && v <= 1 ? v : 1.0 / total);
            }
            i++;
        }
        if (kids.Count == 0)
            return null;
        if (kids.Count == 1)
            return kids[0];
        double sum = 0;
        foreach (double v in shares)
            sum += v;
        var r = new List<double>();
        foreach (double v in shares)
            r.Add(Math.Round(v / sum, 4));
        return new Dictionary<string, object>
        {
            ["d"] = d,
            ["r"] = r,
            ["c"] = kids,
        };
    }
}
