using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

// Who is on the other end of a pipe, told by the system and not by the program itself. Everything that cannot be read is a
// refusal, and nothing is read from or written to a pipe before its check has passed.
//   chilli-cli and the window's pipes: the server must run as this user, from exactly the expected program file. A file whose
//   version text says "Chilli" is not enough there: whoever builds a program writes that text.
//   window pipe of the session host: CheckWindowClient.
static class PipeTrust
{
    [DllImport("kernel32", SetLastError = true)]
    static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint pid);

    [DllImport("kernel32", SetLastError = true)]
    static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint pid);

    [DllImport("kernel32", SetLastError = true)]
    static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

    [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool QueryFullProcessImageNameW(IntPtr h, int flags, StringBuilder name, ref int size);

    [DllImport("advapi32", SetLastError = true)]
    static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("kernel32")]
    static extern bool CloseHandle(IntPtr h);

    const uint QueryLimited = 0x1000,
        TokenQuery = 0x0008;
    const int MaxImagePath = 1024;
    const string Product = "Chilli";

    // null = could not be read
    public sealed class Facts
    {
        public uint? Pid;
        public string Image;
        public SecurityIdentifier User;

        // only for clients of the window pipe, from the program file on disk (ImageFacts)
        public bool PathOk,
            Managed,
            Package;
        public string Product;
    }

    // What a renamed copy of powershell.exe or node.exe does not have: a plain local path (no network, no link to elsewhere),
    // the product name, .NET code (in the program itself or in the .dll beside it), and the folder layout of Chilli.
    public static void ImageFacts(Facts f)
    {
        if (f == null || string.IsNullOrEmpty(f.Image))
            return;
        try
        {
            string image = f.Image,
                dir = Path.GetDirectoryName(image);
            f.PathOk =
                SafePath.IsLocalDrivePath(image)
                && string.Equals(Path.GetFullPath(image), image, StringComparison.OrdinalIgnoreCase)
                && !Redirected(image)
                && !Redirected(dir);
            f.Product = FileVersionInfo.GetVersionInfo(image).ProductName;
            string dll = Path.Combine(dir, Path.GetFileNameWithoutExtension(image) + ".dll");
            f.Managed =
                HasClrHeader(image)
                || (File.Exists(dll) && HasClrHeader(dll) && FileVersionInfo.GetVersionInfo(dll).ProductName == Product);
            f.Package =
                File.Exists(Path.Combine(dir, "Microsoft.Web.WebView2.Core.dll"))
                && File.Exists(Path.Combine(dir, "..", "web", "index.html"));
        }
        catch
        {
            f.PathOk = false;
            f.Managed = false;
            f.Package = false;
        }
    }

    // a link whose target is somewhere else
    static bool Redirected(string path)
    {
        FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
        if ((info.Attributes & FileAttributes.ReparsePoint) == 0)
            return false;
        var target = info.ResolveLinkTarget(true);
        return target == null
            || !string.Equals(Path.GetFullPath(target.FullName), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);
    }

    // does the program file hold .NET code? Its header then has an entry for the .NET runtime.
    public static bool HasClrHeader(string path)
    {
        const ushort DosMagic = 0x5A4D,
            Pe32 = 0x10b,
            Pe32Plus = 0x20b;
        const uint PeMagic = 0x00004550;
        const int DosHeadBytes = 0x40,
            PeOffsetAt = 0x3C,
            PeHeadBytes = 24, // signature and file header
            ClrEntry = 14,
            EntryBytes = 8;
        using (var file = File.OpenRead(path))
        using (var r = new BinaryReader(file))
        {
            if (file.Length < DosHeadBytes || r.ReadUInt16() != DosMagic)
                return false;
            file.Position = PeOffsetAt;
            int pe = r.ReadInt32();
            if (pe <= 0 || pe > file.Length - PeHeadBytes)
                return false;
            file.Position = pe;
            if (r.ReadUInt32() != PeMagic)
                return false;
            file.Position = pe + PeHeadBytes;
            ushort magic = r.ReadUInt16();
            int directories =
                magic == Pe32 ? 96
                : magic == Pe32Plus ? 112
                : -1;
            if (directories < 0)
                return false;
            long entry = pe + PeHeadBytes + directories + ClrEntry * EntryBytes;
            if (entry + EntryBytes > file.Length)
                return false;
            file.Position = entry;
            uint address = r.ReadUInt32(),
                size = r.ReadUInt32();
            return address != 0 && size != 0;
        }
    }

#if MAC
    // user and program file of the process on the other end, told by the system
    static Facts Peer(SafeHandle h)
    {
        var f = new Facts();
        if (MacNative.chilli_peer((int)h.DangerousGetHandle(), out int pid, out int uid) != 0)
            return f;
        f.Pid = (uint)pid;
        f.User = new SecurityIdentifier(uid);
        f.Image = MacNative.PathOf(pid);
        return f;
    }

    public static Facts Read(NamedPipeClientStream p)
    {
        return Peer(p.SafePipeHandle);
    }

    public static Facts ReadClient(NamedPipeServerStream p)
    {
        return Peer(p.SafePipeHandle);
    }

    // stricter than on Windows: the window must be exactly the program file this session host was started by. A host runs
    // from a copy of the app (MacHostCopy.cs) and learns that file once, at its start; an update replaces it in place. Only
    // when that file is gone (the app was moved) the installed app counts too (MacHostCopy.Admits).
    public static string CheckWindowClient(Facts f, SecurityIdentifier me)
    {
        string given = MacHostCopy.WindowExe,
            expected = given == null ? MacNative.PathOf(Environment.ProcessId)
            : MacHostCopy.Admits(given, f?.Image) ? f.Image
            : given;
        return Check(f, me, expected);
    }
#else
    public static Facts Read(NamedPipeClientStream p)
    {
        return GetNamedPipeServerProcessId(p.SafePipeHandle, out uint pid) ? FactsOf(pid) : new Facts();
    }

    public static Facts ReadClient(NamedPipeServerStream p)
    {
        var f = GetNamedPipeClientProcessId(p.SafePipeHandle, out uint pid) ? FactsOf(pid) : new Facts();
        ImageFacts(f);
        return f;
    }

    static Facts FactsOf(uint pid)
    {
        var f = new Facts();
        if (pid == 0)
            return f;
        f.Pid = pid;
        IntPtr process = OpenProcess(QueryLimited, false, pid);
        if (process == IntPtr.Zero)
            return f;
        try
        {
            var image = new StringBuilder(MaxImagePath);
            int length = image.Capacity;
            if (QueryFullProcessImageNameW(process, 0, image, ref length))
                f.Image = image.ToString(0, length);
            f.User = UserOf(process);
        }
        finally
        {
            CloseHandle(process);
        }
        return f;
    }

    static SecurityIdentifier UserOf(IntPtr process)
    {
        if (!OpenProcessToken(process, TokenQuery, out IntPtr token))
            return null;
        try
        {
            using (var identity = new WindowsIdentity(token))
                return identity.User;
        }
        catch
        {
            return null;
        }
        finally
        {
            CloseHandle(token);
        }
    }
#endif

    // null = trusted, else why not
    public static string Check(Facts f, SecurityIdentifier me, string expectedExe)
    {
        if (f == null || f.Pid == null)
            return "the serving process could not be identified";
        if (f.User == null)
            return "the serving process's user could not be read";
        if (me == null || !f.User.Equals(me))
            return "the pipe is served by another " + Os.Say("Windows", "Mac") + " user (" + f.User.Value + ")";
        if (string.IsNullOrEmpty(f.Image))
            return "the serving process's program file could not be read";
        if (string.IsNullOrEmpty(expectedExe))
            return "no expected Chilli.exe";
        string actual,
            expected;
        try
        {
            actual = Path.GetFullPath(f.Image);
            expected = Path.GetFullPath(expectedExe);
        }
        catch
        {
            return "bad program path";
        }
        if (!string.Equals(actual, expected, Os.Mac ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase))
            return "the pipe is served by " + actual + ", not by " + expected;
        return null;
    }

#if !MAC
    // May this program attach to the session host as its window (and so type into every terminal)? It must run as this user and
    // be a Chilli.exe with everything ImageFacts looks for. Any folder is fine: the window of another version must still reach
    // a session host that is running. null = yes, else why not.
    // Not stopped: a program built to look like a Chilli folder, or code put into the real window by a program of this user.
    // The programs are not signed.
    public static string CheckWindowClient(Facts f, SecurityIdentifier me)
    {
        if (f == null || f.Pid == null)
            return "the connecting process could not be identified";
        if (f.User == null)
            return "the connecting process's user could not be read";
        if (me == null || !f.User.Equals(me))
            return "the connecting process belongs to another " + Os.Say("Windows", "Mac") + " user";
        if (string.IsNullOrEmpty(f.Image))
            return "the connecting process's program file could not be read";
        string name;
        try
        {
            name = Path.GetFileName(f.Image);
        }
        catch
        {
            return "bad program path";
        }
        if (!string.Equals(name, "Chilli.exe", StringComparison.OrdinalIgnoreCase))
            return "the connecting program is not Chilli.exe (" + name + ")";
        if (!f.PathOk)
            return "the connecting program is not on a plain local path (network, device or redirected)";
        if (f.Product != Product)
            return "the connecting program's version resource is not Chilli";
        if (!f.Managed)
            return "the connecting program is not the .NET Chilli application";
        if (!f.Package)
            return "the connecting program is not in a Chilli package folder (WebView2 and ..\\web\\index.html missing)";
        return null;
    }
#endif

    // the program files a chilli-cli in folder dir may trust: the one beside it, and the other versions of the same installation
    public static string[] AppExes(string dir)
    {
#if MAC
        // the session host in its copy of the app asks the window it was started by, and no other program
        if (MacHostCopy.WindowExe is string window)
            return File.Exists(window) ? new[] { window } : MacHostCopy.InstallExes();
        // chilli-cli is this very program (Chilli --cli): the exact file macOS names for it, never a path worked out from text
        if (
            Os.NoEnd(dir) == Os.NoEnd(AppContext.BaseDirectory)
            && MacNative.PathOf(Environment.ProcessId) is string own
            && Path.GetFileName(own) == "Chilli"
        )
        {
            // the session host of this user runs from a copy of the app
            var all = MacHostCopy.Exes();
            all.Insert(0, own);
            return all.ToArray();
        }
#endif
        if (Os.Mac)
        {
            dir = Os.NoEnd(Path.GetFullPath(dir));
            return new[]
            {
                Path.Combine(Path.GetFileName(dir) == "MonoBundle" ? Path.Combine(Path.GetDirectoryName(dir), "MacOS") : dir, "Chilli"),
            };
        }
        var exes = InstallPaths.SiblingExes(dir);
        exes.Insert(0, Path.Combine(dir, "Chilli.exe"));
        return exes.ToArray();
    }

    // null = one of the expected programs serves the pipe, else why the first one does not
    public static string CheckAny(Facts f, SecurityIdentifier me, string[] expectedExes)
    {
        if (expectedExes == null || expectedExes.Length == 0)
            return "no expected Chilli.exe";
        string first = null;
        foreach (string exe in expectedExes)
        {
            string why = Check(f, me, exe);
            if (why == null)
                return null;
            first ??= why;
        }
        return first;
    }
}
