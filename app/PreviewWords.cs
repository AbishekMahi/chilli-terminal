using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

// The parts of the agent calls that need no web view: how an element, a key or an address pattern is written, which files may
// be put into a page, and what the full log of requests shows. The work itself is in app/PreviewMore.cs and app/PreviewLab.cs.
static class PreviewWords
{
    const int MaxTarget = 1000,
        MaxPattern = 500;
    static readonly TimeSpan RegexTime = TimeSpan.FromSeconds(1);

    public sealed class Target
    {
        public string Css, // a selector, or
            Role = "", // a kind of element ("" = any) with this name
            Name = "";
    }

    static readonly Regex RoleName = new Regex("^([A-Za-z]{2,30})=(.+)$", RegexOptions.Singleline | RegexOptions.CultureInvariant);

    static readonly string[][] Landmarks =
    {
        new[] { "main", "main" },
        new[] { "nav", "navigation" },
        new[] { "header", "banner" },
        new[] { "footer", "contentinfo" },
        new[] { "aside", "complementary" },
        new[] { "form", "form" },
        new[] { "table", "table" },
        new[] { "dialog", "dialog" },
        new[] { "article", "article" },
    };
    static readonly Regex PartWithMore = new Regex("^(main|nav|header|footer|aside|form|table|dialog|article|section|body)([.#\\[:]|\\s*>|\\s+[.#\\[])", RegexOptions.CultureInvariant);

    // How an element is named when it has no number: #id, .class, [name=x], css=..., testid=..., text=Words, button=Save.
    // Null when it is none of these.
    public static Target Find(string s)
    {
        s = (s ?? "").Trim();
        if (s.Length < 2 || s.Length > MaxTarget)
            return null;
        if (s[0] == '#' || s[0] == '.' || s[0] == '[')
            return new Target { Css = s };
        // the big parts of a page, as preview.text names them
        if (Array.Find(Landmarks, p => Array.IndexOf(p, s.ToLowerInvariant()) >= 0) is { } part)
            return new Target { Css = part[0] + ",[role=" + part[1] + "]" };
        if (PartWithMore.IsMatch(s))
            return new Target { Css = s };
        var m = RoleName.Match(s);
        if (!m.Success)
            return null;
        string how = m.Groups[1].Value,
            what = m.Groups[2].Value.Trim();
        if (what.Length == 0)
            return null;
        switch (how.ToLowerInvariant())
        {
            case "css":
                return new Target { Css = what };
            case "testid":
                return new Target { Css = "[data-testid=" + CssText(what) + "]" };
            case "text":
                return new Target { Name = what };
            default:
                return new Target { Role = how, Name = what };
        }
    }

    static string CssText(string s)
    {
        return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\a ") + "\"";
    }

    // "/words/i" is a pattern, anything else plain words. Null when the pattern is not a good one.
    public static Func<string, bool> Matcher(string s)
    {
        if (string.IsNullOrEmpty(s) || s.Length > MaxPattern)
            return null;
        int end = s.LastIndexOf('/');
        if (s[0] != '/' || end < 2 || s.Substring(end + 1).Trim('i', 'm', 's', 'g', 'u').Length > 0)
            return line => line.Contains(s, StringComparison.OrdinalIgnoreCase);
        var how = RegexOptions.CultureInvariant | RegexOptions.NonBacktracking; // no pattern can hold up the window
        if (s.IndexOf('i', end) > 0)
            how |= RegexOptions.IgnoreCase;
        try
        {
            var r = new Regex(s.Substring(1, end - 1), how, RegexTime);
            return line =>
            {
                try
                {
                    return r.IsMatch(line);
                }
                catch (RegexMatchTimeoutException)
                {
                    return false;
                }
            };
        }
        catch (Exception e) when (e is ArgumentException || e is NotSupportedException)
        {
            return null;
        }
    }

    // The words in base64, or null when they are not plain text.
    public static string TextIn(string base64)
    {
        try
        {
            string s = new UTF8Encoding(false, true).GetString(Convert.FromBase64String(base64));
            foreach (char c in s)
                if (c < ' ' && c != '\n' && c != '\r' && c != '\t')
                    return null;
            return s;
        }
        catch (Exception e) when (e is FormatException || e is ArgumentException)
        {
            return null;
        }
    }

    // The lines that match, each with the ones around it. Parts are separated by a line with "...".
    public static string FindIn(string text, Func<string, bool> match, int around, int max, out int found)
    {
        var lines = text.Split('\n');
        var show = new SortedSet<int>();
        found = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            if (!match(lines[i]))
                continue;
            if (found++ >= max)
                continue;
            for (int k = Math.Max(0, i - around); k <= Math.Min(lines.Length - 1, i + around); k++)
                show.Add(k);
        }
        var b = new StringBuilder();
        int last = -1;
        foreach (int i in show)
        {
            if (last >= 0 && i > last + 1)
                b.Append("...\n");
            b.Append(lines[i]).Append('\n');
            last = i;
        }
        return b.ToString().TrimEnd('\n');
    }

    // An address pattern as in other test tools: * stands for anything without a slash, ** for anything, ? for one character.
    public static Regex Glob(string s)
    {
        if (string.IsNullOrEmpty(s) || s.Length > MaxPattern)
            return null;
        var b = new StringBuilder("^");
        for (int i = 0; i < s.Length; i++)
            if (s[i] == '*' && i + 1 < s.Length && s[i + 1] == '*')
            {
                b.Append(".*");
                i++;
            }
            else if (s[i] == '*')
                b.Append("[^/]*");
            else
                b.Append(s[i] == '?' ? "." : Regex.Escape(s[i].ToString()));
        return new Regex(
            b.Append('$').ToString(),
            RegexOptions.CultureInvariant | RegexOptions.Singleline | RegexOptions.NonBacktracking,
            RegexTime
        );
    }

    // ---- Keys ----

    public const int Alt = 1,
        Ctrl = 2,
        Meta = 4,
        Shift = 8;

    public static int Mod(string s)
    {
        switch ((s ?? "").Trim().ToLowerInvariant())
        {
            case "alt":
                return Alt;
            case "ctrl":
            case "control":
            case "controlormeta":
                return Ctrl;
            case "meta":
            case "cmd":
            case "win":
                return Meta;
            case "shift":
                return Shift;
            default:
                return 0;
        }
    }

    // "shift,ctrl" -> 10. -1 = a word that is none of them.
    public static int Mods(string s)
    {
        int all = 0;
        foreach (string x in (s ?? "").Split(new[] { ',', '+' }, StringSplitOptions.RemoveEmptyEntries))
        {
            int m = Mod(x);
            if (m == 0)
                return -1;
            all |= m;
        }
        return all;
    }

    static readonly Dictionary<string, int> MoreKeys = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
    {
        ["Insert"] = 45,
        ["ContextMenu"] = 93,
        ["CapsLock"] = 20,
        ["PrintScreen"] = 44,
        ["Pause"] = 19,
    };

    // "ctrl+shift+k", "F2", "a", "enter", "ArrowUp". Null when there is no such key.
    public static PreviewInput.Key Key(string s, out int mods)
    {
        mods = 0;
        s = s ?? "";
        if (s.Length == 0 || s.Length > 60)
            return null;
        // the last part is the key, and it may be "+" itself
        int cut = s.LastIndexOf('+', s.Length - 1);
        if (cut == s.Length - 1)
            cut = s.Length > 1 && s[s.Length - 2] == '+' ? s.Length - 2 : -1;
        if (cut > 0)
        {
            mods = Mods(s.Substring(0, cut));
            if (mods < 0)
                return null;
        }
        string k = cut > 0 ? s.Substring(cut + 1) : s;
        var one = Single(k, (mods & Shift) != 0);
        // with ctrl, alt or the Windows key a key writes nothing
        if (one != null && (mods & (Alt | Ctrl | Meta)) != 0)
            one.Text = "";
        return one;
    }

    static PreviewInput.Key Single(string k, bool shift)
    {
        var known = PreviewInput.Find(k.StartsWith("Arrow", StringComparison.OrdinalIgnoreCase) ? k.Substring(5) : k);
        if (known != null)
            return new PreviewInput.Key
            {
                Name = known.Name,
                Code = known.Code,
                Text = known.Text,
                Vk = known.Vk,
            };
        switch (Mod(k))
        {
            case Alt:
                return Named("Alt", "AltLeft", 18);
            case Ctrl:
                return Named("Control", "ControlLeft", 17);
            case Meta:
                return Named("Meta", "MetaLeft", 91);
            case Shift:
                return Named("Shift", "ShiftLeft", 16);
        }
        foreach (var x in MoreKeys)
            if (x.Key.Equals(k, StringComparison.OrdinalIgnoreCase))
                return Named(x.Key, x.Key, x.Value);
        if (k.Length > 1 && (k[0] == 'f' || k[0] == 'F') && int.TryParse(k.AsSpan(1), out int f) && f >= 1 && f <= 24)
            return Named("F" + f, "F" + f, 111 + f);
        if (k.Length != 1 || char.IsControl(k[0]) || char.IsSurrogate(k[0]))
            return null;
        char c = k[0],
            up = char.ToUpperInvariant(c);
        if (up >= 'A' && up <= 'Z')
        {
            string w = (shift ? up : c).ToString();
            return new PreviewInput.Key
            {
                Name = w,
                Code = "Key" + up,
                Text = w,
                Vk = up,
            };
        }
        bool digit = c >= '0' && c <= '9';
        return new PreviewInput.Key
        {
            Name = k,
            Code = digit ? "Digit" + c : "",
            Text = k,
            Vk = digit ? c : 0,
        };
    }

    static PreviewInput.Key Named(string name, string code, int vk)
    {
        return new PreviewInput.Key
        {
            Name = name,
            Code = code,
            Vk = vk,
        };
    }

    // The clipboard is the user's: a page must neither get what is in it nor change it.
    public static bool IsClipboard(PreviewInput.Key k, int mods)
    {
        if (k.Vk == 45)
            return (mods & (Shift | Ctrl)) != 0;
        return (mods & (Ctrl | Meta)) != 0 && (k.Vk == 'C' || k.Vk == 'V' || k.Vk == 'X') || k.Vk == 46 && (mods & Shift) != 0;
    }

    // ---- Files that go into a page ----

    static readonly Regex Private = new Regex(
        @"^(.*\.env(\..*)?|.*\.(pem|key|pfx|p12|kdbx|ppk)|id_(rsa|ed25519|ecdsa|dsa)(\.pub)?|.*(secret|credential|password)s?.*|\.npmrc|\.pypirc|\.netrc|\.git-credentials)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    );

    // Null when an agent may put this file into a page: a plain file inside one of the folders, and none that holds secrets.
    public static string FileRefused(string file, IEnumerable<string> folders)
    {
        if (!SafePath.IsPlainFilePath(file) || !File.Exists(file))
            return "there is no such file (use the full path)";
        string full;
        try
        {
            full = Path.GetFullPath(file);
            // a link inside the folder could lead out of it
            for (FileSystemInfo x = new FileInfo(full); x != null; x = Parent(x))
                if ((x.Attributes & FileAttributes.ReparsePoint) != 0)
                    return "this file is reached through a link";
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException)
        {
            return "this file cannot be read";
        }
        foreach (string part in full.Split('\\', '/'))
            if (part == ".git" || part == ".ssh" || part == ".aws" || Private.IsMatch(part))
                return "this file may hold secrets, so agents cannot put it into a page";
        foreach (string d in folders)
        {
            if (string.IsNullOrEmpty(d))
                continue;
            string root = Path.GetFullPath(d).TrimEnd('\\', '/');
            if (root.Length > 2 && full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                // a session in the home folder: programs keep their sign-ins in hidden folders and AppData
                foreach (string part in full.Substring(root.Length + 1).Split('\\', '/'))
                    if (
                        part[0] == '.'
                        || part.Equals("AppData", StringComparison.OrdinalIgnoreCase)
                        || part.Equals("Library", StringComparison.OrdinalIgnoreCase)
                    )
                        return "this file may hold secrets, so agents cannot put it into a page";
                return null;
            }
        }
        return "only files in the folder of the session can be put into a page";
    }

    static FileSystemInfo Parent(FileSystemInfo x)
    {
        return x is FileInfo f ? f.Directory : ((DirectoryInfo)x).Parent;
    }

    // ---- Requests ----

    static readonly HashSet<string> Parts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Image",
        "Font",
        "Stylesheet",
        "Script",
        "Media",
        "Ping",
        "Manifest",
    };

    // A picture, script or font that simply loaded is left out of the full list unless it is asked for.
    public static bool Plain(NetEntry x)
    {
        return Parts.Contains(x.type) && x.error.Length == 0 && !x.blocked && x.status < 400;
    }

    // A stop pattern of a Mac is matched by WebKit for every request, so it may have only a few stars.
    public const int MaxStopStars = 4;

    public static int Stars(string s)
    {
        int n = 0;
        for (int i = 0; i < (s ?? "").Length; i++)
            if (s[i] == '*' && (i == 0 || s[i - 1] != '*'))
                n++;
        return n;
    }

    // The name of a compiled block list of WebKit: another text, another name, so that no tab can get the list of another.
    public static string RuleName(string rules)
    {
        return "chilli-preview-"
            + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(rules))).Substring(0, 32);
    }

    // The same pattern for the block list of WebKit (app-mac/MacPreviewNet.cs), which knows only a part of the expressions and
    // only plain ASCII. Null: it cannot be written so.
    public static string UrlFilter(string s)
    {
        if (Glob(s) == null || Stars(s) > MaxStopStars)
            return null;
        var b = new StringBuilder("^");
        for (int i = 0; i < s.Length; i++)
            if (s[i] <= ' ' || s[i] > '~')
                return null;
            else if (s[i] == '*' && i + 1 < s.Length && s[i + 1] == '*')
            {
                b.Append(".*");
                while (i + 1 < s.Length && s[i + 1] == '*')
                    i++; // a row of stars is one: each ".*" makes the rule dearer
            }
            else if (s[i] == '*')
                b.Append("[^/]*");
            else if (s[i] == '?')
                b.Append('.');
            else
                b.Append("\\^$.|+()[]{}".IndexOf(s[i]) < 0 ? "" : "\\").Append(s[i]);
        return b.Append('$').ToString();
    }

    // ---- How an element can be named in a test ----

    // attributes: name, value, name, value ... as the web view gives them
    public static List<string> Locators(string role, string name, IList<string> attributes)
    {
        string A(string k)
        {
            for (int i = 0; i + 1 < attributes.Count; i += 2)
                if (attributes[i] == k)
                    return attributes[i + 1];
            return "";
        }
        var all = new List<string>();
        string Q(string s)
        {
            return "'" + s.Replace("\\", "\\\\").Replace("'", "\\'").Replace("\n", "\\n") + "'";
        }
        if (A("data-testid").Length > 0)
            all.Add("getByTestId(" + Q(A("data-testid")) + ")");
        if (role.Length > 0 && name.Length > 0)
            all.Add("getByRole(" + Q(role.ToLowerInvariant()) + ", { name: " + Q(name) + " })");
        if (A("placeholder").Length > 0)
            all.Add("getByPlaceholder(" + Q(A("placeholder")) + ")");
        if (A("id").Length > 0)
            all.Add("locator(" + Q("[id=" + CssText(A("id")) + "]") + ")");
        else if (A("name").Length > 0)
            all.Add("locator(" + Q("[name=" + CssText(A("name")) + "]") + ")");
        return all;
    }
}
