using System;
using System.Collections.Generic;
using System.IO;

// Where this copy of Chilli lives: installed by the setup program (<root>\versions\<version>\bin\Chilli.exe, with a small
// starter <root>\Chilli.exe that always opens the current version) or a plain unpacked folder.
static class InstallPaths
{
    const int MaxVersions = 20;

    // <root> for ...\<root>\versions\<v>\bin, else null. The marker file is written by the setup program.
    public static string RootOf(string binDir)
    {
        try
        {
            string bin = Path.GetFullPath(binDir).TrimEnd('\\');
            if (!SafePath.IsLocalDrivePath(bin))
                return null;
            string version = Path.GetDirectoryName(bin),
                versions = Path.GetDirectoryName(version ?? ""),
                root = Path.GetDirectoryName(versions ?? "");
            if (
                string.IsNullOrEmpty(root)
                || !Path.GetFileName(bin).Equals("bin", StringComparison.OrdinalIgnoreCase)
                || !Path.GetFileName(versions).Equals("versions", StringComparison.OrdinalIgnoreCase)
            )
                return null;
            return File.Exists(Path.Combine(root, "current.txt")) ? root : null;
        }
        catch
        {
            return null;
        }
    }

    // the program file to write into shortcuts and menus: it must still be right after an update
    public static string PublicExe(string exe)
    {
        string root = RootOf(Path.GetDirectoryName(exe));
        if (root == null)
            return exe;
        string starter = Path.Combine(root, "Chilli.exe");
        return File.Exists(starter) ? starter : exe;
    }

    // chilli-cli: after an update the sessions still run in the previous version's program, so the program files of the other
    // versions of the SAME installation are expected too. Exact paths under this root, nothing else; empty when not installed.
    public static List<string> SiblingExes(string binDir)
    {
        var exes = new List<string>();
        try
        {
            string root = RootOf(binDir);
            if (root == null)
                return exes;
            foreach (string version in Directory.GetDirectories(Path.Combine(root, "versions")))
                if (exes.Count < MaxVersions && (File.GetAttributes(version) & FileAttributes.ReparsePoint) == 0)
                    exes.Add(Path.Combine(version, "bin", "Chilli.exe"));
        }
        catch { } // fewer programs are trusted then, never more
        return exes;
    }
}
