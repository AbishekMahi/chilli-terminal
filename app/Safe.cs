using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;

// Checks for paths and texts that other programs control, and safe writing of the state files. No window code.

static class SafePath
{
    const int MaxPath = 4096;

    // A path from a terminal program or a state file is only touched when it is a plain full path on a drive (C:\work, C:/work).
    // Refused: \\server\share (Windows would send the user's password hash there, and a server that is not reachable makes the
    // caller hang), \\?\ and \\.\, relative paths, streams, wildcards, quotes, invisible characters. isLocalDrivePath in
    // web/safe.js is the same rule; both pass tests/cwd-cases.json.
    public static bool IsLocalDrivePath(string p)
    {
        if (Os.Mac)
            return IsLocalMacPath(p);
        if (string.IsNullOrEmpty(p) || p.Length < 3 || p.Length > MaxPath)
            return false;
        char d = p[0];
        if (!((d >= 'A' && d <= 'Z') || (d >= 'a' && d <= 'z')))
            return false;
        if (p[1] != ':' || (p[2] != '\\' && p[2] != '/'))
            return false;
        for (int i = 2; i < p.Length; i++)
        {
            char c = p[i];
            if (c == ':' || c == '"' || c == '<' || c == '>' || c == '|' || c == '?' || c == '*')
                return false;
            if (c < 0x20 || (c >= 0x7f && c <= 0x9f))
                return false;
            if (TextClean.IsInvisible(c))
                return false;
            if (TextClean.IsTag(p, i))
                return false;
        }
        return true;
    }

    // macOS: a full path, no control or invisible characters, no double quote or backslash (they could break out of quotes),
    // nothing below the automounter folders /net and /Network (touching those contacts another computer).
    // Same rule in web/safe.js (shared cases: tests/cwd-cases-mac.json).
    static bool IsLocalMacPath(string p)
    {
        if (string.IsNullOrEmpty(p) || p.Length > MaxPath || p[0] != '/' || p.Length > 1 && p[1] == '/')
            return false;
        for (int i = 0; i < p.Length; i++)
        {
            char c = p[i];
            if (c == '"' || c == '\\' || c < 0x20 || (c >= 0x7f && c <= 0x9f) || TextClean.IsInvisible(c))
                return false;
            if (TextClean.IsTag(p, i))
                return false;
        }
        return !Below(p, "/net") && !Below(p, "/Network");
    }

    static bool Below(string p, string dir)
    {
        string full; // /tmp/../net/x is /net/x
        try
        {
            full = Path.GetFullPath(p);
        }
        catch
        {
            return true;
        }
        return full.Equals(dir, StringComparison.OrdinalIgnoreCase) || full.StartsWith(dir + "/", StringComparison.OrdinalIgnoreCase);
    }

    // For a file that is read, saved or opened. No part may be the name of a device (CON, NUL.txt, COM1: Windows opens the device)
    // or end in a dot or space (Windows drops those, so "x.exe." would run x.exe). isPlainFilePath in web/safe.js is the same.
    public static bool IsPlainFilePath(string p)
    {
        if (!IsLocalDrivePath(p))
            return false;
        if (Os.Mac)
            return !Below(p, "/dev");
        foreach (var part in p.Substring(3).Split('\\', '/'))
        {
            if (part.Length == 0)
                continue;
            if (part.EndsWith('.') || part.EndsWith(' '))
            {
                if (part != "." && part != "..")
                    return false;
                continue;
            }
            if (IsDeviceName(part))
                return false;
        }
        return true;
    }

    static bool IsDeviceName(string part)
    {
        int dot = part.IndexOf('.');
        string name = (dot >= 0 ? part.Substring(0, dot) : part).TrimEnd(' ').ToUpperInvariant();
        if (name == "CON" || name == "PRN" || name == "AUX" || name == "NUL" || name == "CONIN$" || name == "CONOUT$" || name == "CLOCK$")
            return true;
        // Windows also takes the small digits 1 to 3 for a port
        return name.Length == 4
            && (name.StartsWith("COM", StringComparison.Ordinal) || name.StartsWith("LPT", StringComparison.Ordinal))
            && (char.IsDigit(name[3]) || name[3] == '\u00B9' || name[3] == '\u00B2' || name[3] == '\u00B3');
    }

    // What the viewer should do with a path: "dir", "file", "missing" (parentExists: its folder is there) or "refused", and then
    // it was not touched on the disk at all.
    public static string Classify(string p, out bool parentExists)
    {
        parentExists = false;
        if (!IsPlainFilePath(p))
            return "refused";
        if (Directory.Exists(p))
            return "dir";
        if (File.Exists(p))
            return "file";
        try
        {
            string up = Path.GetDirectoryName(p.TrimEnd('\\', '/'));
            parentExists = !string.IsNullOrEmpty(up) && Directory.Exists(up);
        }
        catch { }
        return "missing";
    }
}

static class TextClean
{
    // characters nobody sees, or that turn the direction of the text: a title or path would read differently
    public static bool IsInvisible(char c)
    {
        return c == '\u061C'
            || (c >= '\u200B' && c <= '\u200F')
            || (c >= '\u2028' && c <= '\u202E')
            || (c >= '\u2060' && c <= '\u2069')
            || c == '\uFEFF';
    }

    // the invisible "tag" characters U+E0000 to U+E007F, which can hide a whole text
    public static bool IsTag(string text, int at)
    {
        return text[at] == '\uDB40' && at + 1 < text.Length && text[at + 1] >= '\uDC00' && text[at + 1] <= '\uDC7F';
    }

    // Text of a program for a title or a notification: at most max characters, control characters become spaces, invisible ones go.
    // Cut first, so a huge text is not read to its end.
    public static string Clean(string s, int max)
    {
        if (string.IsNullOrEmpty(s))
            return "";
        if (s.Length > max * 4)
            s = s.Substring(0, max * 4);
        var sb = new StringBuilder(Math.Min(s.Length, max));
        for (int i = 0; i < s.Length && sb.Length < max; i++)
        {
            char c = s[i];
            if (IsTag(s, i))
            {
                i++;
                continue;
            }
            if (IsInvisible(c))
                continue;
            sb.Append(c < 0x20 || (c >= 0x7f && c <= 0x9f) ? ' ' : c);
        }
        if (sb.Length > 0 && char.IsHighSurrogate(sb[sb.Length - 1]))
            sb.Length--;
        return sb.ToString();
    }

    public static string Clip(string s, int max)
    {
        return s == null ? ""
            : s.Length <= max ? s
            : s.Substring(0, max) + " …";
    }
}

// The state files (tabs.json, sids.json, window.json, config.json). Each is written to a second file first and then swapped in,
// so a power cut never leaves half a file; the version before stays as <name>.bak and is read when the file is damaged.
// UTF-8 without a mark at the start.
static class SafeFile
{
    public const long MaxRead = 1024 * 1024;
    const int SwapTries = 5,
        SwapWaitMs = 40;
    static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

    public static void WriteAtomic(string path, string text)
    {
        string tmp = path + ".tmp",
            bak = path + ".bak";
        byte[] bytes = Utf8.GetBytes(text ?? "");
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(bytes, 0, bytes.Length);
            fs.Flush(true);
        }
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                if (File.Exists(path))
                    File.Replace(tmp, path, bak, true);
                else
                    File.Move(tmp, path);
                return;
            }
            catch (IOException) when (attempt < SwapTries)
            {
                Thread.Sleep(SwapWaitMs); // another program (a virus scanner, an editor) has it open for a moment
            }
            catch (IOException)
            {
                // it stays open: written in place, after a copy was kept
                try
                {
                    if (File.Exists(path))
                        File.Copy(path, bak, true);
                }
                catch { }
                File.Copy(tmp, path, true);
                try
                {
                    File.Delete(tmp);
                }
                catch { }
                return;
            }
        }
    }

    // text of the file without a mark at the start, or null when it is missing, empty or larger than MaxRead
    public static string ReadCapped(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.Length == 0 || file.Length > MaxRead)
            return null;
        return File.ReadAllText(path).TrimStart('\uFEFF');
    }

    // the file if it passes the check, else its .bak if that passes, else null
    public static string ReadValid(string path, Func<string, bool> valid)
    {
        foreach (var p in new[] { path, path + ".bak" })
        {
            try
            {
                string t = ReadCapped(p);
                if (t != null && valid(t))
                    return t;
            }
            catch { }
        }
        return null;
    }

    // <path>.bak = the last text that could be read, for a file the user edits by hand (config.json)
    public static void KeepLastGood(string path, string text)
    {
        try
        {
            string bak = path + ".bak";
            if (File.Exists(bak) && File.ReadAllText(bak).TrimStart('\uFEFF') == text)
                return;
            string tmp = bak + ".tmp";
            File.WriteAllText(tmp, text, Utf8);
            File.Move(tmp, bak, true);
        }
        catch { }
    }

    static bool IsJsonKind(string t, JsonValueKind kind)
    {
        try
        {
            using (var d = JsonDocument.Parse(t))
                return d.RootElement.ValueKind == kind;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsJsonArray(string t)
    {
        return IsJsonKind(t, JsonValueKind.Array);
    }

    public static bool IsJsonObject(string t)
    {
        return IsJsonKind(t, JsonValueKind.Object);
    }
}
