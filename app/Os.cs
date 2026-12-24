using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

// The one switch between the two systems for code that both share (no window code here).
static class Os
{
    public static readonly bool Mac = OperatingSystem.IsMacOS();

    // names of programs are compared as "claude.exe", "node.exe" ... everywhere; on a Mac MemInfo adds the ".exe", so the
    // rules (and their tests) are the same on both systems. This takes it off again for the screen.
    public static string Shown(string exe)
    {
        return Mac && exe != null && exe.EndsWith(".exe", StringComparison.Ordinal) ? exe.Substring(0, exe.Length - 4) : exe;
    }

    public static char Sep
    {
        get { return Path.DirectorySeparatorChar; }
    }

    // a folder of the system itself, where no project can put a file: programs are started from it
    public static string Neutral
    {
        get { return Mac ? "/" : Environment.SystemDirectory; }
    }

    public static string NoEnd(string dir)
    {
        return Mac ? (dir.Length > 1 ? dir.TrimEnd('/') : dir) : dir.TrimEnd('\\');
    }

    // file names that mean the same file. macOS disks can tell "A" from "a", so there only the same letters count.
    public static StringComparer NameSet
    {
        get { return Mac ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase; }
    }
    public static StringComparison Names
    {
        get { return Mac ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase; }
    }

    // text = the text for a Mac; the Windows text stays where it was
    public static string Say(string win, string mac)
    {
        return Mac ? mac : win;
    }

    // a path typed into a shell, as Terminal does it: a backslash before everything a shell could read as more than a letter
    public static string ShellPath(string p)
    {
        var sb = new StringBuilder();
        foreach (char c in p ?? "")
        {
            bool plain = c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || "_@%+=:,./~-".IndexOf(c) >= 0 || c >= 0x80;
            if (!plain)
                sb.Append('\\');
            sb.Append(c);
        }
        return sb.ToString();
    }

    // one word for sh, bash, zsh and fish, whatever is in it. (fish reads \ inside '...' too, so a backslash stands outside.)
    public static string ShQuote(string s)
    {
        return "'" + (s ?? "").Replace("\\", "\0").Replace("'", "'\\''").Replace("\0", "'\\\\'") + "'";
    }

    // name of a pipe; on a Mac the full path of a socket in a folder only this user can open. (.NET would put a bare name in the
    // temporary folder, which macOS cleans after some days: a session host that runs for a week would be lost.)
    // The path of a socket may hold 103 bytes, so a long name is shortened to its hash.
    public static string Pipe(string name)
    {
        if (!Mac)
            return name;
        string dir = Path.Combine(Profile.LocalDir, "run");
        PrivateDir(dir);
        string p = Path.Combine(dir, name);
        if (Encoding.UTF8.GetByteCount(p) <= 100)
            return p;
        string h = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(p))).Substring(0, 16).ToLowerInvariant();
        p = Path.Combine(dir, h);
        if (Encoding.UTF8.GetByteCount(p) <= 100)
            return p;
        dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".chilli-run");
        PrivateDir(dir);
        return Path.Combine(dir, h);
    }

    // a folder only this user can open (macOS: 700; Windows folders below the profile are private already)
    public static void PrivateDir(string dir)
    {
        Directory.CreateDirectory(dir);
        if (Mac && new DirectoryInfo(dir).LinkTarget != null)
            throw new IOException("the folder " + Path.GetFileName(dir) + " is a link"); // it could lead to the sockets of another profile
        if (Mac)
            File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }
}

// macOS stand-in for Windows DPAPI (LauncherSeal, Snapshots, GitTrust, the queue): AES-256-GCM with a random key of this user in
// <data>/seal.key (mode 600, folder 700). Same promise as DPAPI "current user": other accounts cannot open or make a seal,
// programs of the same user could. Not the Keychain: an app without a paid Apple signature would ask for the Mac password
// again after every update.
//   blob = 1 | nonce(12) | tag(16) | data      the entropy text is the associated data
static class MacSeal
{
    public static string DirOverride; // tests only
    static readonly object gate = new object();
    static byte[] key;
    static string keyDir;

    const byte Version = 1;
    const int KeyBytes = 32,
        NonceBytes = 12,
        TagBytes = 16,
        TagAt = 1 + NonceBytes,
        DataAt = TagAt + TagBytes;

    static byte[] Key(bool make)
    {
        lock (gate)
        {
            string dir = DirOverride ?? Profile.LocalDir,
                f = Path.Combine(dir, "seal.key");
            if (key != null && keyDir == dir)
                return key;
            for (int i = 0; i < 2; i++)
            {
                try
                {
                    var fi = new FileInfo(f);
                    if (fi.Exists)
                    {
                        // a link, or a file others may read or write, is not our key: refuse instead of trusting it
                        if (fi.LinkTarget != null || (File.GetUnixFileMode(f) & ~(UnixFileMode.UserRead | UnixFileMode.UserWrite)) != 0)
                            return null;
                        var b = File.ReadAllBytes(f);
                        if (b.Length != KeyBytes)
                            return null;
                        key = b;
                        keyDir = dir;
                        return key;
                    }
                    if (!make)
                        return null;
                    Os.PrivateDir(dir);
                    string tmp = f + "." + Environment.ProcessId + ".tmp";
                    using (
                        var s = new FileStream(
                            tmp,
                            new FileStreamOptions
                            {
                                Mode = FileMode.Create,
                                Access = FileAccess.Write,
                                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
                            }
                        )
                    )
                    {
                        s.Write(RandomNumberGenerator.GetBytes(KeyBytes));
                        s.Flush(true);
                    }
                    try
                    {
                        File.Move(tmp, f, false);
                    }
                    catch (IOException)
                    {
                        File.Delete(tmp);
                    } // another Chilli was first: use its key
                }
                catch
                {
                    return null;
                }
            }
            return null;
        }
    }

    public static byte[] Protect(byte[] data, byte[] entropy)
    {
        var k = Key(true);
        if (k == null || data == null)
            return null;
        var blob = new byte[DataAt + data.Length];
        blob[0] = Version;
        var nonce = blob.AsSpan(1, NonceBytes);
        RandomNumberGenerator.Fill(nonce);
        using (var aes = new AesGcm(k, TagBytes))
            aes.Encrypt(nonce, data, blob.AsSpan(DataAt), blob.AsSpan(TagAt, TagBytes), entropy);
        return blob;
    }

    public static byte[] Unprotect(byte[] blob, byte[] entropy)
    {
        if (blob == null || blob.Length < DataAt || blob[0] != Version)
            return null;
        var k = Key(false);
        if (k == null)
            return null;
        var data = new byte[blob.Length - DataAt];
        try
        {
            using (var aes = new AesGcm(k, TagBytes))
                aes.Decrypt(blob.AsSpan(1, NonceBytes), blob.AsSpan(DataAt), blob.AsSpan(TagAt, TagBytes), data, entropy);
            return data;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
