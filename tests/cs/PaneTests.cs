using System;
using System.Text.Json;

// app\Panes.cs: the split layout kept in tabs.json (additive "panes" key). Same rules as web/panetree.js restore().
static class PaneTests
{
    static string C(string json)
    {
        using (var d = JsonDocument.Parse(json))
        {
            var o = PaneLayout.Clean(d.RootElement);
            return o == null ? "null" : JsonSerializer.Serialize(o);
        }
    }

    public static void Run(Action<string, Func<bool>> T)
    {
        T(
            "panes: two side by side kept",
            () => C("{\"d\":\"h\",\"r\":[0.5,0.5],\"c\":[1,2]}") == "{\"d\":\"h\",\"r\":[0.5,0.5],\"c\":[1,2]}"
        );
        T(
            "panes: nested kept",
            () =>
                C("{\"d\":\"h\",\"r\":[0.6,0.4],\"c\":[{\"d\":\"v\",\"r\":[0.5,0.5],\"c\":[1,4]},2]}")
                == "{\"d\":\"h\",\"r\":[0.6,0.4],\"c\":[{\"d\":\"v\",\"r\":[0.5,0.5],\"c\":[1,4]},2]}"
        );
        T("panes: one pane is no split", () => C("{\"d\":\"h\",\"c\":[1]}") == "null");
        T("panes: a bare id is no split", () => C("3") == "null");
        T("panes: duplicate ids dropped", () => C("{\"d\":\"h\",\"c\":[1,1,2]}") == "{\"d\":\"h\",\"r\":[0.5,0.5],\"c\":[1,2]}");
        T(
            "panes: strings, fractions, negatives dropped",
            () => C("{\"d\":\"h\",\"c\":[\"1\",1.5,-2,0,3,4]}") == "{\"d\":\"h\",\"r\":[0.5,0.5],\"c\":[3,4]}"
        );
        T("panes: bad direction refused", () => C("{\"d\":\"x\",\"c\":[1,2]}") == "null");
        T("panes: array at the top refused", () => C("[1,2]") == "null");
        T(
            "panes: extra keys (folder, command) not kept",
            () =>
            {
                string s = C("{\"d\":\"v\",\"c\":[1,2],\"cmd\":\"calc\",\"cwd\":\"\\\\\\\\host\\\\x\"}");
                return s == "{\"d\":\"v\",\"r\":[0.5,0.5],\"c\":[1,2]}";
            }
        );
        T(
            "panes: bad shares repaired",
            () => C("{\"d\":\"h\",\"r\":[\"x\",-1],\"c\":[1,2]}") == "{\"d\":\"h\",\"r\":[0.5,0.5],\"c\":[1,2]}"
        );
        T("panes: shares normalised", () => C("{\"d\":\"h\",\"r\":[0.3,0.3],\"c\":[1,2]}") == "{\"d\":\"h\",\"r\":[0.5,0.5],\"c\":[1,2]}");
        T(
            "panes: at most 9 panes",
            () =>
            {
                var sb = new System.Text.StringBuilder("{\"d\":\"h\",\"c\":[");
                for (int i = 1; i <= 16; i++)
                    sb.Append(i).Append(i < 16 ? "," : "");
                sb.Append("]}");
                using (var d = JsonDocument.Parse(C(sb.ToString())))
                    return d.RootElement.GetProperty("c").GetArrayLength() == 9;
            }
        );
        T(
            "panes: too many children refused",
            () =>
            {
                var sb = new System.Text.StringBuilder("{\"d\":\"h\",\"c\":[");
                for (int i = 1; i <= 17; i++)
                    sb.Append(i).Append(i < 17 ? "," : "");
                sb.Append("]}");
                return C(sb.ToString()) == "null";
            }
        );
        T(
            "panes: depth capped",
            () =>
            {
                string s = "1";
                for (int i = 0; i < 30; i++)
                    s = "{\"d\":\"" + (i % 2 == 0 ? "h" : "v") + "\",\"c\":[" + (100 + i) + "," + s + "]}";
                string o = C(s);
                return o != "null" && !o.Contains("\"c\":[1]") && o.Length < 4096;
            }
        );
        T(
            "panes: one-child split collapses",
            () => C("{\"d\":\"h\",\"c\":[{\"d\":\"v\",\"c\":[1,2]}]}") == "{\"d\":\"v\",\"r\":[0.5,0.5],\"c\":[1,2]}"
        );
        // Zoom state
        T(
            "panes: zoomed pane id kept",
            () => C("{\"d\":\"h\",\"r\":[0.5,0.5],\"c\":[1,2],\"z\":2}") == "{\"d\":\"h\",\"r\":[0.5,0.5],\"c\":[1,2],\"z\":2}"
        );
        T(
            "panes: zoom id not in the view dropped",
            () => C("{\"d\":\"h\",\"c\":[1,2],\"z\":7}") == "{\"d\":\"h\",\"r\":[0.5,0.5],\"c\":[1,2]}"
        );
        T(
            "panes: zoom as text / fraction / object dropped",
            () =>
                C("{\"d\":\"h\",\"c\":[1,2],\"z\":\"2\"}") == C("{\"d\":\"h\",\"c\":[1,2],\"z\":1.5}")
                && C("{\"d\":\"h\",\"c\":[1,2],\"z\":{\"a\":1}}") == "{\"d\":\"h\",\"r\":[0.5,0.5],\"c\":[1,2]}"
        );
        T(
            "panes: zoom only read on the root",
            () =>
                C("{\"d\":\"h\",\"c\":[{\"d\":\"v\",\"c\":[1,4],\"z\":4},2]}")
                == "{\"d\":\"h\",\"r\":[0.5,0.5],\"c\":[{\"d\":\"v\",\"r\":[0.5,0.5],\"c\":[1,4]},2]}"
        );
        T("panes: huge number refused", () => C("{\"d\":\"h\",\"c\":[1,99999999999]}") == "null");
        // an old (1.0.0) build reads a tabs.json written by a split build: entries keep id/kind/cwd/name, "panes" is just an extra key
        T(
            "panes: tabs.json with panes is still a valid saved list for an old page",
            () =>
            {
                string tj =
                    "[{\"id\":1,\"kind\":\"shell\",\"cwd\":\"C:\\\\x\",\"name\":\"\",\"panes\":{\"d\":\"h\",\"r\":[0.5,0.5],\"c\":[1,2]}},{\"id\":2,\"kind\":\"claude\",\"cwd\":\"C:\\\\x\",\"name\":\"\"}]";
                using (var d = JsonDocument.Parse(tj))
                {
                    var a = d.RootElement;
                    return SafeFile.IsJsonArray(tj)
                        && a[0].GetProperty("id").GetInt32() == 1
                        && a[1].GetProperty("kind").GetString() == "claude";
                }
            }
        );
    }
}
