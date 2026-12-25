using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

// Websites in the preview, and what the user picks in a page.
static class PreviewPickTests
{
    public static void Run(string dir, Action<string, Func<bool>> Test)
    {
        void T(string name, bool ok)
        {
            Test(name, () => ok);
        }
        var allow = new List<string> { "dev.test", "192.168.1.1" };
        using (var d = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "preview-web-cases.json"))))
            foreach (var c in d.RootElement.EnumerateArray())
            {
                string u = c.GetProperty("u").GetString();
                bool ok = c.GetProperty("ok").GetBoolean();
                T("website " + u, PreviewUrl.Check(u, allow, true).Ok == ok);
                if (u.StartsWith("http"))
                    T("website loads " + u, (PreviewUrl.Request(u, allow, true, null, out _, true) == PreviewUrl.Verdict.Allow) == ok);
            }
        T(
            "website: no files of this PC",
            PreviewUrl.Request("file:///C:/a/b.png", allow, true, "C:\\a", out _, true) == PreviewUrl.Verdict.Block
        );
        T("website: ws of this PC", PreviewUrl.Request("ws://localhost:3000/", allow, true, null, out _, true) == PreviewUrl.Verdict.Block);
        T("a page of this PC still loads no website", !PreviewUrl.Check("https://example.org/", allow).Ok);

        string Json(object o)
        {
            return JsonSerializer.Serialize(o);
        }
        var p = PreviewPick.Read(
            Json(
                new
                {
                    element = "b\u001b[2J\u202e" + new string('x', 900),
                    text = 5,
                    x = 10.4,
                    y = 20,
                    w = 100,
                    h = 50,
                    vw = 400,
                    vh = 800,
                }
            )
        );
        T("pick: read", p != null && p.x == 10 && p.w == 100 && p.text == "");
        T(
            "pick: no control characters, shortened",
            p != null && !p.element.Contains('\u001b') && !p.element.Contains('\u202e') && p.element.Length <= 201
        );
        T(
            "pick: nothing or nonsense",
            PreviewPick.Read("") == null
                && PreviewPick.Read("{") == null
                && PreviewPick.Read("[1]") == null
                && PreviewPick.Read("{}") == null
                && PreviewPick.Read(
                    Json(
                        new
                        {
                            element = "b",
                            vw = 0,
                            vh = 5,
                        }
                    )
                ) == null
                && PreviewPick.Read(new string(' ', PreviewPick.MaxJson + 1)) == null
        );
        T("pick: area on a sharp screen, cut at the edge", p != null && p.Area(800, 1600) == (0, 0, 268, 188));
        var far = PreviewPick.Read(
            Json(
                new
                {
                    element = "b",
                    x = 0,
                    y = 5000,
                    w = 10,
                    h = 10,
                    vw = 400,
                    vh = 800,
                }
            )
        );
        T("pick: out of sight has no picture", far != null && far.Area(400, 800) == null);
    }
}
