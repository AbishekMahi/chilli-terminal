using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

// Seals of this user account. A launcher that skips the permission questions needs one: the user ticks "I understand"
// in Settings > Launchers, and the seal holds for exactly that name, type, folder and options. A plain "yes" in the
// settings file would let a copied or edited launcher say it by itself.
// seal = base64(system protection(SHA-256(text), key text)). GitTrust.cs, Watcher.cs and Snapshots.cs seal their data
// here too.
static class LauncherSeal
{
    public const int Version = 1;
    const int MaxSeal = 4096;
    const string EntropyText = "Chilli.launcher-ack.v1";

    public static string Canonical(string name, string kind, string folder, string options, int version = Version)
    {
        return JsonSerializer.Serialize(
            new object[]
            {
                "chilli-launcher-ack",
                version,
                (name ?? "").Trim(),
                (kind ?? "").Trim(),
                (folder ?? "").Trim(),
                (options ?? "").Trim(),
            }
        );
    }

    static byte[] Hash(string canonical) => SHA256.HashData(Encoding.UTF8.GetBytes(canonical));

    public static string Make(string name, string kind, string folder, string options) =>
        MakeWith(Canonical(name, kind, folder, options), EntropyText);

    // Null when the system could not seal it.
    public static string MakeWith(string canonical, string entropy)
    {
        byte[] b = Lock(Hash(canonical), entropy);
        return b == null ? null : Convert.ToBase64String(b);
    }

    public static bool Check(string seal, string name, string kind, string folder, string options) =>
        CheckWith(seal, Canonical(name, kind, folder, options), EntropyText);

    // True only when the seal opens for this user account with this key text and holds exactly this text.
    public static bool CheckWith(string seal, string canonical, string entropy)
    {
        if (string.IsNullOrEmpty(seal) || seal.Length > MaxSeal)
            return false;
        byte[] blob;
        try
        {
            blob = Convert.FromBase64String(seal);
        }
        catch (FormatException)
        {
            return false;
        }
        byte[] inner = Unlock(blob, entropy);
        return inner != null && CryptographicOperations.FixedTimeEquals(inner, Hash(canonical));
    }

    // ---- Protection by the system ----
    [StructLayout(LayoutKind.Sequential)]
    struct Blob
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CryptProtectData(
        ref Blob pDataIn,
        string szDataDescr,
        ref Blob pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        ref Blob pDataOut
    );

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CryptUnprotectData(
        ref Blob pDataIn,
        IntPtr ppszDataDescr,
        ref Blob pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        ref Blob pDataOut
    );

    [DllImport("kernel32.dll")]
    static extern IntPtr LocalFree(IntPtr h);

    const int UiForbidden = 0x1;

    // Null when it fails.
    internal static byte[] Lock(byte[] data, string entropy) => Run(data, Encoding.UTF8.GetBytes(entropy), true);

    internal static byte[] Unlock(byte[] data, string entropy) => Run(data, Encoding.UTF8.GetBytes(entropy), false);

    static byte[] Run(byte[] data, byte[] entropy, bool protect)
    {
        if (Os.Mac)
            return protect ? MacSeal.Protect(data, entropy) : MacSeal.Unprotect(data, entropy);
        var hIn = GCHandle.Alloc(data, GCHandleType.Pinned);
        var hEn = GCHandle.Alloc(entropy, GCHandleType.Pinned);
        var bin = new Blob { cbData = data.Length, pbData = hIn.AddrOfPinnedObject() };
        var ben = new Blob { cbData = entropy.Length, pbData = hEn.AddrOfPinnedObject() };
        var bout = new Blob();
        try
        {
            bool ok = protect
                ? CryptProtectData(ref bin, "Chilli launcher acknowledgement", ref ben, IntPtr.Zero, IntPtr.Zero, UiForbidden, ref bout)
                : CryptUnprotectData(ref bin, IntPtr.Zero, ref ben, IntPtr.Zero, IntPtr.Zero, UiForbidden, ref bout);
            if (!ok || bout.pbData == IntPtr.Zero)
                return null;
            var r = new byte[bout.cbData];
            Marshal.Copy(bout.pbData, r, 0, bout.cbData);
            return r;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (bout.pbData != IntPtr.Zero)
                LocalFree(bout.pbData);
            hIn.Free();
            hEn.Free();
        }
    }
}
