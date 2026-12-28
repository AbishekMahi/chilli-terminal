using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

// The command line of the window. It is read here without WinForms, so it can be tested.
//   Chilli.exe --claude --cwd DIR [--prompt "text"] [--name "tab name"] [--split right|down] [file ...]

// One start of Chilli. As JSON it also goes to a window that is open already, so the names stay as they are.
class Req
{
    public bool claude { get; set; }
    public string cwd { get; set; }
    public List<string> files { get; set; } = new List<string>();
    public bool raise { get; set; }
    public string action { get; set; }
    public string shot { get; set; }
    public string prompt { get; set; }
    public string name { get; set; }
    public string split { get; set; } // right, down or null
    public bool splitBad { get; set; } // --split without a usable value: a normal tab opens, and the window says so
}

static class LaunchArgs
{
    // Only these two words ever leave this method, else null. The window and the page check the value again.
    public static string SplitValue(string value)
    {
        if (string.Equals(value, "right", StringComparison.OrdinalIgnoreCase))
            return "right";
        return string.Equals(value, "down", StringComparison.OrdinalIgnoreCase) ? "down" : null;
    }

    const int MaxHanded = 10;

    // Folders and files that macOS hands over (Dock icon, "Open With", the Finder service), one request each. A path that is
    // not a plain local one is left out. The Finder service is for folders only.
    public static List<Req> Handed(IEnumerable<string> paths, bool foldersOnly)
    {
        var list = new List<Req>();
        foreach (string p in paths.Take(MaxHanded))
        {
            if (!SafePath.IsLocalDrivePath(p))
                continue;
            var r = new Req { raise = true };
            if (Directory.Exists(p))
                r.cwd = p;
            else if (foldersOnly)
                continue;
            else
                r.files.Add(p);
            list.Add(r);
        }
        return list;
    }

    public static Req Parse(string[] args)
    {
        var req = new Req();
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            if (a == "--claude")
                req.claude = true;
            else if (a == "--cwd" && i + 1 < args.Length)
                req.cwd = args[++i];
            else if (a == "--action" && i + 1 < args.Length)
                req.action = args[++i];
            else if (a == "--prompt" && i + 1 < args.Length)
                req.prompt = args[++i];
            else if (a == "--name" && i + 1 < args.Length)
                req.name = args[++i];
            else if (a == "--shot" && i + 1 < args.Length)
            {
                req.shot = args[++i];
                req.raise = true;
            }
            else if (a == "--split")
            {
                // the next argument is the value unless it is another option; an unknown word is never opened as a file
                string raw = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[++i] : null;
                string v = SplitValue(raw);
                if (v == null || (req.split != null && req.split != v))
                    req.splitBad = true;
                else if (!req.splitBad)
                    req.split = v;
            }
            else if (!a.StartsWith("--", StringComparison.Ordinal))
            {
                try
                {
                    req.files.Add(Path.GetFullPath(a));
                }
                catch { } // not a path
            }
        }
        if (req.splitBad)
            req.split = null;
        return req;
    }
}
