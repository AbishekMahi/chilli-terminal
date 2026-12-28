using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

// The saved project keys in one sealed file: DPAPI of this user on Windows, AES with this user's own key on the Mac (Os.cs).
// Other accounts cannot open it; a program of the same user that tries could. A file that cannot be read is never replaced.
sealed class VaultStore
{
    const string Entropy = "Chilli.project-keys.v1";
    readonly string file;
    readonly object gate = new object();
    VaultData data;

    public VaultStore(string folder)
    {
        file = Path.Combine(folder, "keys.sealed");
    }

    // null = there is a file and it cannot be read
    public VaultData Read()
    {
        lock (gate)
        {
            if (data != null)
                return Copy(data);
            if (!File.Exists(file) && !File.Exists(file + ".bak"))
                return new VaultData();
            string text = SafeFile.ReadValid(file, t => Open(t) != null);
            data = Open(text);
            return data == null ? null : Copy(data);
        }
    }

    static VaultData Copy(VaultData d)
    {
        return JsonSerializer.Deserialize<VaultData>(JsonSerializer.SerializeToUtf8Bytes(d));
    }

    static VaultData Open(string text)
    {
        try
        {
            byte[] plain = string.IsNullOrEmpty(text) ? null : LauncherSeal.Unlock(Convert.FromBase64String(text), Entropy);
            return plain == null ? null : VaultCore.Read(plain);
        }
        catch (Exception e) when (e is FormatException || e is CryptographicException)
        {
            return null;
        }
    }

    // false = not saved, everything is as before
    public bool Change(Func<VaultData, bool> change)
    {
        lock (gate)
        {
            var d = Read();
            if (d == null || !change(d))
                return false;
            if (d.Keys.Count > VaultCore.MaxKeys || d.Grants.Count > VaultCore.MaxGrants)
                return false;
            d.Grants.RemoveAll(g => !d.Keys.Any(k => k.Id == g.Key));
            byte[] sealedData = LauncherSeal.Lock(JsonSerializer.SerializeToUtf8Bytes(d), Entropy);
            if (sealedData == null)
                return false;
            string text = Convert.ToBase64String(sealedData);
            if (text.Length > SafeFile.MaxRead)
                return false;
            Os.PrivateDir(Path.GetDirectoryName(file));
            SafeFile.WriteAtomic(file, text);
            SafeFile.WriteAtomic(file, text); // the copy of the version before would keep a deleted key
            data = d;
            return true;
        }
    }

    public static string NewId()
    {
        return Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
    }
}
