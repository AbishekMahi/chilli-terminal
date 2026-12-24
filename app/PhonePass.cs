using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

// The user's password for phones. A phone needs it on top of its own key: when it is paired and when it comes back after a
// pause. Checked on the PC, inside the encrypted channel. On disk only salt + PBKDF2 of it, sealed like the list of phones.
static class PhonePass
{
    public const int Min = 6,
        Max = 64,
        Rounds = 600000;
    public static string PathOverride;
    internal static int TestRounds; // tests only
    static string FilePath
    {
        get { return PathOverride ?? Path.Combine(Profile.RoamingDir, "remote-pass.dat"); }
    }
    static readonly object gate = new object();

    sealed class Rec
    {
        public int v { get; set; }
        public int n { get; set; }
        public string s { get; set; }
        public string h { get; set; }
    }

    public static bool IsSet
    {
        get
        {
            lock (gate)
                return Load() != null;
        }
    }

    // why it is no good, or null
    public static string Problem(string p)
    {
        p = Norm(p);
        if (p.Length < Min)
            return "Use at least " + Min + " characters.";
        if (p.Length > Max)
            return "Use at most " + Max + " characters.";
        foreach (char c in p)
            if (char.IsControl(c))
                return "Use letters, numbers and signs only.";
        bool same = true,
            row = true;
        for (int i = 1; i < p.Length; i++)
        {
            if (p[i] != p[0])
                same = false;
            if (p[i] != p[i - 1] + 1)
                row = false;
        }
        return same || row || "password,passwort,qwerty,qwertz,chilli,654321,123123".Split(',').AsSpan().IndexOf(p.ToLowerInvariant()) >= 0
            ? "This one is too easy to guess."
            : null;
    }

    static string Norm(string p)
    {
        return (p ?? "").Trim().Normalize(NormalizationForm.FormKC);
    }

    static byte[] Hash(string p, byte[] salt, int n)
    {
        return Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(Norm(p)), salt, n, HashAlgorithmName.SHA256, 32);
    }

    public static void Set(string p)
    {
        if (Problem(p) != null)
            throw new ArgumentException("password");
        var salt = RandomNumberGenerator.GetBytes(16);
        int n = TestRounds > 0 ? TestRounds : Rounds;
        var b = WorkspaceStore.Protect(
            JsonSerializer.SerializeToUtf8Bytes(
                new Rec
                {
                    v = 1,
                    n = n,
                    s = Convert.ToBase64String(salt),
                    h = Convert.ToBase64String(Hash(p, salt, n)),
                }
            )
        );
        lock (gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            File.WriteAllBytes(FilePath + ".tmp", b);
            File.Move(FilePath + ".tmp", FilePath, true);
        }
    }

    // one at a time (the hash is slow on purpose); no password, a damaged file or anything unexpected = no
    public static bool Check(string p)
    {
        if (p == null || p.Length > 4 * Max)
            return false;
        lock (gate)
            try
            {
                var r = Load();
                return r != null
                    && CryptographicOperations.FixedTimeEquals(Hash(p, Convert.FromBase64String(r.s), r.n), Convert.FromBase64String(r.h));
            }
            catch
            {
                return false;
            }
    }

    static Rec Load()
    {
        try
        {
            if (!File.Exists(FilePath) || new FileInfo(FilePath).Length > 8192)
                return null;
            var r = JsonSerializer.Deserialize<Rec>(WorkspaceStore.Unprotect(File.ReadAllBytes(FilePath)));
            return
                r != null
                && r.v == 1
                && r.n >= 1000
                && r.n <= 10000000
                && Convert.FromBase64String(r.s ?? "").Length == 16
                && Convert.FromBase64String(r.h ?? "").Length == 32
                ? r
                : null;
        }
        catch
        {
            return null;
        }
    }
}
