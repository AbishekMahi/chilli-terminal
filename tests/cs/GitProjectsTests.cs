using System;
using System.IO;
using System.Linq;

// app\GitProjects.cs: which projects below a folder are found. Nothing here starts git.
static class GitProjectsTests
{
    public static void Run(Action<string, Func<bool>> T)
    {
        string root = GitTrust.Final(Directory.CreateTempSubdirectory("chilli-projects").FullName, out _);

        string Repo(string name)
        {
            string at = Path.Combine(new[] { root }.Concat(name.Split('/')).ToArray());
            Directory.CreateDirectory(Path.Combine(at, ".git"));
            File.WriteAllText(Path.Combine(at, ".git", "HEAD"), "ref: refs/heads/main\n");
            return at;
        }
        string[] Names() => GitProjects.Under(root, out _).Select(x => x.name).ToArray();

        T("git projects: an empty folder has none", () => Names().Length == 0);
        Repo("shop");
        Repo("api");
        Repo("clients/site");
        Repo("clients/deep/er");
        Repo("shop/sub");
        Repo("node_modules/pkg");
        Repo(".hidden");
        Directory.CreateDirectory(Path.Combine(root, "empty", ".git"));
        T(
            "git projects: two folders deep, nested ones too, near ones first",
            () => Names().SequenceEqual(new[] { "api", "shop", "clients/site", "shop/sub" })
        );
        T(
            "git projects: the repository is the project's own",
            () =>
                GitProjects.Under(root, out _).All(x => x.repo.Top == Path.Combine(root, x.name.Replace('/', Path.DirectorySeparatorChar)))
        );
        T(
            "git projects: a .git that names a folder which is not there is left out",
            () =>
            {
                string at = Path.Combine(root, "broken");
                Directory.CreateDirectory(at);
                File.WriteAllText(Path.Combine(at, ".git"), "something else");
                bool ok = !Names().Contains("broken");
                Directory.Delete(at, true);
                return ok;
            }
        );
        T(
            "git projects: links are not followed",
            () =>
            {
                string link = Path.Combine(root, "link");
                try
                {
                    Directory.CreateSymbolicLink(link, Path.Combine(root, "clients", "deep"));
                }
                catch (IOException)
                {
                    // Windows without the right to make links
                    return true;
                }
                bool ok = !Names().Any(n => n.StartsWith("link"));
                Directory.Delete(link);
                return ok;
            }
        );
        T(
            "git projects: at most the limit, and it says so",
            () =>
            {
                GitProjects.Under(root, out bool before);
                for (int i = 0; i < GitProjects.MaxProjects; i++)
                    Repo("many/p" + i);
                int n = GitProjects.Under(root, out bool more).Count;
                return !before && more && n == GitProjects.MaxProjects;
            }
        );
        string home = Path.GetDirectoryName(root);
        T(
            "git projects: never a whole drive, the home folder or a folder above it",
            () =>
                GitProjects.TooWide(Path.GetPathRoot(root), home)
                && GitProjects.TooWide(home, home)
                && GitProjects.TooWide(Path.GetDirectoryName(home), home)
                && !GitProjects.TooWide(root, home)
        );
        T(
            "git projects: alternates that name each other end soon",
            () =>
            {
                string a = Repo("loop/a");
                for (int i = 0; i < 40; i++)
                {
                    string info = Path.Combine(root, "loop", "o" + i, "info");
                    Directory.CreateDirectory(info);
                    File.WriteAllLines(Path.Combine(info, "alternates"), Enumerable.Range(0, 40).Select(k => "../o" + k));
                }
                Directory.CreateDirectory(Path.Combine(a, ".git", "objects", "info"));
                File.WriteAllText(Path.Combine(a, ".git", "objects", "info", "alternates"), "../../../o0\n");
                var w = System.Diagnostics.Stopwatch.StartNew();
                RepoCheck.Pointer(a, out _, out _);
                return w.Elapsed < TimeSpan.FromSeconds(5);
            }
        );
        T(
            "git projects: a folder that is not there, or on the network",
            () => GitProjects.Under(Path.Combine(root, "no"), out _).Count == 0 && GitProjects.Under(@"\\server\share", out _).Count == 0
        );
        Directory.Delete(root, true);
    }
}
