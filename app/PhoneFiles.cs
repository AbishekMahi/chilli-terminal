using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

// Files a phone sends to a session. Only a phone that may answer can send one. The PC picks folder and name, a phone never does;
// only kinds on this list are taken, nothing is opened or started, and files go after 7 days.
static class PhoneFiles
{
    public const int MaxBytes = 15 * 1024 * 1024,
        MaxPerMessage = 5,
        KeepDays = 7;
    public const long MaxAll = 300L * 1024 * 1024;
    static readonly HashSet<string> Kinds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".png",
        ".jpg",
        ".jpeg",
        ".gif",
        ".webp",
        ".heic",
        ".heif",
        ".pdf",
        ".txt",
        ".md",
        ".csv",
        ".json",
        ".log",
        ".xml",
        ".yml",
        ".yaml",
        ".toml",
        ".html",
        ".css",
        ".js",
        ".ts",
        ".tsx",
        ".jsx",
        ".py",
        ".cs",
        ".java",
        ".kt",
        ".swift",
        ".go",
        ".rs",
        ".rb",
        ".php",
        ".sql",
        ".c",
        ".h",
        ".cpp",
        ".docx",
        ".xlsx",
        ".pptx",
        ".odt",
        ".ods",
        ".odp",
        ".epub",
        ".rtf",
        ".tsv",
    };
    internal static string TestDir;

    // no space in the Mac path: Claude takes a bare picture path as a picture
    public static string Dir
    {
        get
        {
            return TestDir
                ?? (
                    Os.Mac
                        ? Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                            "Library",
                            "Caches",
                            "io.github.abishekmahi.chilli",
                            "phone-files"
                        )
                        : Path.Combine(Profile.LocalDir, "phone-files")
                );
        }
    }

    public static bool Picture(string path)
    {
        return Regex.IsMatch(path ?? "", @"\.(png|jpe?g|gif|webp)\z", RegexOptions.IgnoreCase);
    }

    // an iPhone photo: Claude cannot read this kind, so the window makes a jpeg of it before it is saved
    public static bool Apple(string name)
    {
        return Regex.IsMatch(name ?? "", @"\.hei[cf]\z", RegexOptions.IgnoreCase);
    }

    // "../../a b.png" -> "a-b.png"; null = a kind that is not taken
    public static string CleanName(string name)
    {
        if (name == null || name.Length > 300)
            return null;
        name = name.Substring(name.LastIndexOfAny(new[] { '/', '\\', ':' }) + 1);
        string ext = Path.GetExtension(name).ToLowerInvariant();
        if (!Kinds.Contains(ext))
            return null;
        string stem = Regex.Replace(name.Substring(0, name.Length - ext.Length), @"[^A-Za-z0-9_-]+", "-").Trim('-');
        if (stem.Length > 40)
            stem = stem.Substring(0, 40);
        return (stem.Length == 0 ? "file" : stem) + ext;
    }

    // null = refused (no room, or the folder is not a plain folder of ours)
    public static string Save(string name, byte[] data)
    {
        name = CleanName(name);
        if (name == null || Apple(name) || data == null || data.Length == 0 || data.Length > MaxBytes)
            return null;
        string dir = Dir;
        Os.PrivateDir(dir);
        var di = new DirectoryInfo(dir);
        if (!di.Exists || di.LinkTarget != null)
            return null;
        Clean(di);
        if (di.GetFiles().Sum(f => f.Length) + data.Length > MaxAll)
            return null;
        string path = Path.Combine(dir, Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant() + "-" + name);
        using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            fs.Write(data, 0, data.Length);
        if (Os.Mac)
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        return path;
    }

    public static void Clean()
    {
        try
        {
            var d = new DirectoryInfo(Dir);
            if (d.Exists && d.LinkTarget == null)
                Clean(d);
        }
        catch { }
    }

    static void Clean(DirectoryInfo d)
    {
        foreach (var f in d.GetFiles())
            if ((DateTime.UtcNow - f.LastWriteTimeUtc).TotalDays > KeepDays)
                try
                {
                    f.Delete();
                }
                catch { }
    }
}
