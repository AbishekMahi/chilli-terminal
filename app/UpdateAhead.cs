using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

// Which version is downloaded ahead of time, and where an update from inside Chilli is not possible. Rules only; the window
// side is app/UpdateHost.cs.
static class UpdateAhead
{
    public const string Scoop = "scoop update chilli",
        Winget = "winget upgrade AbishekMahi.Chilli",
        Brew = "brew upgrade --cask chilli-terminal";

    // Only a release that is newer than this one and complete; never an older one. The list has no drafts or test versions.
    public static string Target(IEnumerable<UpdateCore.Release> list, string mine)
    {
        return list?.FirstOrDefault(r => r.setup && UpdateCore.Newer(r.version, mine))?.version;
    }

    // Does Scoop look after the folder of this program? Then only Scoop may change it.
    public static bool FromScoop(string exe, params string[] scoopRoots)
    {
        string path = (exe ?? "").Replace('/', '\\');
        if (path.IndexOf("\\scoop\\apps\\", StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
        return scoopRoots.Any(root =>
            !string.IsNullOrWhiteSpace(root)
            && path.StartsWith(root.Replace('/', '\\').TrimEnd('\\') + "\\apps\\", StringComparison.OrdinalIgnoreCase)
        );
    }

    public static bool Writable(string dir)
    {
        try
        {
            string probe = Path.Combine(dir, ".chilli-write-test-" + Environment.ProcessId);
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
            return true;
        }
        catch (Exception)
        {
            return false; // whatever the reason, nothing can be installed there
        }
    }

    // Windows: the command that updates this installation when Chilli must not, else null. root = the installed folder.
    public static string WindowsCommand(string exe, string root, params string[] scoopRoots)
    {
        return FromScoop(exe, scoopRoots) ? Scoop
            : root != null && !Writable(root) ? Winget
            : null;
    }
}
