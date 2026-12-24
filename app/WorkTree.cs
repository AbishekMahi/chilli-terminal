using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

// Tells a watcher whether the code in a git folder is still what it was: one text for the committed files and the content of
// everything that git reports as changed or new. Null when unknown (no repository, an ignored folder, submodules, too much,
// too slow); then the user is asked. Not seen are files that git ignores and changes hidden with "git update-index".
static class WorkTree
{
    public const int MaxFiles = 2000;
    public const long MaxBytes = 64L * 1024 * 1024;
    const int QuickMs = 3000,
        ListMs = 4000,
        StatusMs = 5000;

    public static string Print(string cwd, Func<GitTrust.Repo, bool> allowed, out string top)
    {
        top = null;
        try
        {
            if (!SafePath.IsLocalDrivePath(cwd))
                return null;
            // Git runs only where the user allowed it.
            if (GitTrust.Find(cwd, out var r) != null || r == null || allowed == null || !allowed(r))
                return null;
            string t = r.Top,
                at = GitTrust.Final(cwd, out _);
            if (string.IsNullOrEmpty(at) || File.Exists(Path.Combine(t, ".gitmodules")))
                return null;
            var env = GitSafe.NoNet;
            if (GitSafe.Prepare(r, env) != null)
                return null;
            string Git(int ms, out int x, params string[] a)
            {
                return GitSafe.Run(GitSafe.Args(r, a), env, ms, out x, avoid: t);
            }
            if (at.Length > t.Length)
            {
                Git(
                    QuickMs,
                    out int ix,
                    "check-ignore",
                    "-q",
                    "--",
                    Os.Mac ? at.Substring(Os.NoEnd(t).Length + 1) : at.Substring(t.TrimEnd('\\').Length + 1).Replace('\\', '/')
                );
                if (ix != 1)
                    return null; // ignored, so git would not see a change here
            }
            string head = Git(QuickMs, out int hx, "rev-parse", "--verify", "-q", "HEAD^{tree}");
            if (hx != 0 && hx != 1)
                return null;
            // Git would use the settings of a repository inside this one, and those can name a program to run.
            string ls = Git(ListMs, out int gx, "ls-files", "-s", "-z");
            if (gx != 0 || ls == null || ls.StartsWith("160000 ") || ls.Contains("\0160000 "))
                return null;
            string st = Git(
                StatusMs,
                out int sx,
                "status",
                "--porcelain",
                "-z",
                "--untracked-files=all",
                "--no-renames",
                "--ignore-submodules=all"
            );
            if (sx != 0 || st == null)
                return null;
            var names = st.Split('\0').Where(x => x.Length > 3).ToList();
            if (names.Count > MaxFiles)
                return null;
            long left = MaxBytes;
            var sb = new StringBuilder((hx == 0 ? head.Trim() : "none") + "\n");
            foreach (var n in names)
            {
                string f = GitSafe.Inside(t, n.Substring(3));
                if (f == null)
                    return null;
                sb.Append(n).Append('\n');
                if (Directory.Exists(f))
                    return null; // a repository in it, into which git does not look
                if (!File.Exists(f))
                {
                    sb.Append("gone\n");
                    continue;
                }
                if (!UiAgentCore.NoLinkBelow(f, t))
                    return null;
                using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    left -= fs.Length;
                    if (left < 0)
                        return null;
                    sb.Append(Convert.ToHexString(SHA256.HashData(fs))).Append('\n');
                }
            }
            top = t;
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
        }
        catch
        {
            top = null;
            return null;
        }
    }
}
