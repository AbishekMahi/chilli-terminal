using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

// Git runs in a folder only after the user allowed it there with a click (GitTrustHost.cs), because the files of a
// repository decide what git does.
// One entry is one repository: the real paths of its top folder and its git folder, and the ids of these folders. All
// of it is compared before every run, so a replaced folder or another USB stick asks again. Repositories below or
// beside it are not covered.
// The list is sealed for this user account and bound to this data folder: a file written by hand or copied counts as
// empty.
static class GitTrust
{
    public sealed class Repo
    {
        public string Top { get; set; }
        public string Git { get; set; }
        public string Common { get; set; }
        public string Id { get; set; }
        public long At { get; set; }
    }

    sealed class Box
    {
        public int v { get; set; }
        public string where { get; set; }
        public List<Repo> items { get; set; }
    }

    const string Key = "Chilli.git-trust.v1";
    const int Max = 500;
    internal static string FileName = Path.Combine(Profile.RoamingDir, "gittrust.dat");
    static readonly object gate = new object();

    // The repository a folder is in, found without running git. Null = no problem (r is null when the folder is in no
    // repository), otherwise the reason: "network" or "unclear".
    public static string Find(string cwd, out Repo r)
    {
        r = null;
        try
        {
            if (!SafePath.IsLocalDrivePath(cwd) || !Directory.Exists(cwd))
                return null;
            string w = RepoCheck.Way(cwd);
            if (w != null)
                return w;
            string at = Final(cwd, out _);
            if (at == null)
                return "unclear";
            if (at == "")
                return "network";
            for (string d = at; d != null; d = Path.GetDirectoryName(d))
            {
                w = RepoCheck.Pointer(d, out string g, out string c);
                if (w != null)
                    return w;
                if (g == null)
                    continue;
                if (Directory.Exists(Path.Combine(d, ".git")) && !File.Exists(Path.Combine(g, "HEAD")))
                    // an empty .git folder is not a repository
                    continue;
                string top = Final(d, out string i1),
                    git = Final(g, out string i2),
                    com = Final(c, out string i3);
                if (top == "" || git == "" || com == "")
                    return "network";
                if (top == null || git == null || com == null)
                    return "unclear";
                r = new Repo
                {
                    Top = top,
                    Git = git,
                    Common = com,
                    Id = i1 + "|" + i2 + "|" + i3,
                };
                return null;
            }
            return null;
        }
        catch
        {
            r = null;
            return "unclear";
        }
    }

    internal static bool Same(Repo a, Repo b)
    {
        return a.Top == b.Top && a.Git == b.Git && a.Common == b.Common && a.Id == b.Id;
    }

    public static bool Has(Repo r)
    {
        return r != null && List().Any(x => Same(x, r));
    }

    public static List<Repo> List()
    {
        lock (gate)
            try
            {
                string t = SafeFile.ReadCapped(FileName);
                if (t == null)
                    return new List<Repo>();
                byte[] raw = LauncherSeal.Unlock(Convert.FromBase64String(t), Key);
                if (raw == null)
                    return new List<Repo>();
                var b = JsonSerializer.Deserialize<Box>(Encoding.UTF8.GetString(raw));
                return b != null && b.v == 1 && b.where == Where && b.items != null
                    ? b.items.Where(x => x != null && x.Top != null && x.Git != null && x.Common != null && x.Id != null).ToList()
                    : new List<Repo>();
            }
            catch
            {
                return new List<Repo>();
            }
    }

    static string Where => Path.GetFullPath(FileName).ToLowerInvariant();

    static bool Save(List<Repo> l)
    {
        try
        {
            byte[] b = LauncherSeal.Lock(
                Encoding.UTF8.GetBytes(
                    JsonSerializer.Serialize(
                        new Box
                        {
                            v = 1,
                            where = Where,
                            items = l,
                        }
                    )
                ),
                Key
            );
            if (b == null)
                return false;
            Directory.CreateDirectory(Path.GetDirectoryName(FileName));
            SafeFile.WriteAtomic(FileName, Convert.ToBase64String(b));
            // an older list would bring a removed folder back
            try
            {
                File.Delete(FileName + ".bak");
            }
            catch { }
            return true;
        }
        catch
        {
            return false;
        }
    }

    // Called only after the user's click.
    public static bool Add(Repo r)
    {
        lock (gate)
        {
            var l = List();
            l.RemoveAll(x => x.Top == r.Top);
            r.At = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            l.Insert(0, r);
            if (l.Count > Max)
                l.RemoveRange(Max, l.Count - Max);
            return Save(l);
        }
    }

    public static bool Remove(string top)
    {
        lock (gate)
        {
            var l = List();
            return l.RemoveAll(x => x.Top == top) == 0 || Save(l);
        }
    }

    // ---- The real path and id of a folder ----
#if MAC
    // Null = cannot be told, "" = on another computer. id = the id of the disk, which stays after a restart, and that
    // of the folder.
    internal static string Final(string dir, out string id)
    {
        string s = MacNative.Final(dir, out id);
        return string.IsNullOrEmpty(s) || SafePath.IsLocalDrivePath(s) ? s : null;
    }
#else
    const uint ShareAll = 7,
        OpenExisting = 3,
        BackupSemantics = 0x02000000, // needed to open a folder
        DirectoryAttribute = 0x10;
    const int MaxPath = 4200;

    [StructLayout(LayoutKind.Sequential)]
    struct Info
    {
        public uint attr,
            c1,
            c2,
            a1,
            a2,
            w1,
            w2,
            vol,
            sizeH,
            sizeL,
            links,
            idH,
            idL;
    }

    [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr sec, uint how, uint flags, IntPtr template);

    [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern uint GetFinalPathNameByHandleW(SafeFileHandle h, StringBuilder s, uint n, uint flags);

    [DllImport("kernel32", SetLastError = true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle h, out Info i);

    // Null = cannot be told, "" = on another computer.
    internal static string Final(string dir, out string id)
    {
        id = "";
        using (var h = CreateFileW(@"\\?\" + Path.GetFullPath(dir), 0, ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics, IntPtr.Zero))
        {
            if (h.IsInvalid || !GetFileInformationByHandle(h, out Info i) || (i.attr & DirectoryAttribute) == 0)
                return null;
            var sb = new StringBuilder(MaxPath);
            uint n = GetFinalPathNameByHandleW(h, sb, MaxPath, 0);
            if (n == 0 || n >= MaxPath)
                return null;
            string s = sb.ToString();
            if (s.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
                return "";
            if (!s.StartsWith(@"\\?\"))
                return null;
            s = s.Substring(4);
            if (!SafePath.IsLocalDrivePath(s))
                return null;
            id = i.vol.ToString("x") + ":" + i.idH.ToString("x") + ":" + i.idL.ToString("x");
            return s;
        }
    }
#endif
}
