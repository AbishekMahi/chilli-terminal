using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

// The git projects in the folders below an open folder, for a main folder that only holds other projects. Looks for a .git and
// starts nothing: git still asks for every project (GitTrust).
static class GitProjects
{
    public const int MaxDepth = 2,
        MaxProjects = 30;
    const int MaxFolders = 3000;

    static readonly HashSet<string> Skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules",
        "bower_components",
        "vendor",
        "bin",
        "obj",
        "out",
        "dist",
        "build",
        "target",
        "venv",
        "__pycache__",
    };

    // Links are never followed: they can lead out of the folder or to another computer.
    static readonly EnumerationOptions Plain = new EnumerationOptions
    {
        AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System,
        IgnoreInaccessible = true,
    };

    // name = the path below the folder, with /. more = there are projects or folders that were not looked at.
    public static List<(string name, GitTrust.Repo repo)> Under(string folder, out bool more)
    {
        more = false;
        var found = new List<(string, GitTrust.Repo)>();
        try
        {
            // the same order as GitTrust.Find: Final follows links, so the way there is checked before
            if (!LocalDrive.IsLocalDisk(folder) || RepoCheck.Way(folder) != null)
                return found;
            string root = GitTrust.Final(folder, out _);
            if (string.IsNullOrEmpty(root) || TooWide(root, Home()))
                return found;
            int seen = 0;
            var level = new List<string> { root };
            for (int depth = 1; depth <= MaxDepth; depth++)
            {
                var next = new List<string>();
                foreach (string parent in level)
                foreach (string dir in Folders(parent, MaxFolders - seen + 1))
                {
                    if (++seen > MaxFolders)
                    {
                        more = true;
                        return found;
                    }
                    next.Add(dir);
                    // Pointer first: it refuses a .git that leads to another computer before anything opens it
                    if (RepoCheck.Pointer(dir, out string git, out _) != null || git == null)
                        continue;
                    if (GitTrust.Find(dir, out var r) != null || r == null || r.Top != dir)
                        continue;
                    if (found.Count == MaxProjects)
                    {
                        more = true;
                        return found;
                    }
                    found.Add((Path.GetRelativePath(root, dir).Replace('\\', '/'), r));
                }
                level = next;
            }
        }
        catch { }
        return found;
    }

    static List<string> Folders(string parent, int most)
    {
        try
        {
            return Directory
                .EnumerateDirectories(parent, "*", Plain)
                .Where(d => !Path.GetFileName(d).StartsWith('.') && !Skip.Contains(Path.GetFileName(d)))
                .Take(Math.Max(0, most))
                .OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch
        {
            return new List<string>();
        }
    }

    static string Home()
    {
        string h = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return string.IsNullOrEmpty(h) ? "" : GitTrust.Final(h, out _) ?? h;
    }

    // A whole drive, the home folder and everything above it hold far more than one project.
    internal static bool TooWide(string root, string home)
    {
        if (Path.GetDirectoryName(root) == null)
            return true;
        for (string d = home; !string.IsNullOrEmpty(d); d = Path.GetDirectoryName(d))
            if (string.Equals(d, root, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }
}
