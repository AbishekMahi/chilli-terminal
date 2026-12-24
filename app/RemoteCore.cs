using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

// Phone access, the parts without sockets: pairing codes, device keys, Host and Origin checks, the list of phones.
// See docs/REMOTE-SECURITY.txt.
//   pairing code : 128 bits from the OS RNG, only inside the QR code (after the #, so no server sees it), valid 2 minutes,
//                  single use, compared in constant time. A wrong one costs its connection half a second; 20 cancel the code.
//   device key   : a P-256 key pair made by the phone's browser, private half not extractable. Chilli keeps the public
//                  half (DPAPI-sealed file). Each connection signs fresh keys (RemoteCrypto.cs), so nothing that is sent
//                  or stored here can be used to log in.
//   identity     : a device is who can sign for a key in the store. Names the phone sends are labels only.
sealed class RemotePairing
{
    public const int CodeSeconds = 120,
        MaxWrong = 20;
    string code;
    DateTime codeUntil;
    int wrong;
    readonly Func<DateTime> now;

    public RemotePairing(Func<DateTime> clock = null)
    {
        now = clock ?? (() => DateTime.UtcNow);
    }

    public string NewCode()
    {
        lock (this)
        {
            code = PhoneCrypto.Url64(RandomNumberGenerator.GetBytes(16));
            codeUntil = now().AddSeconds(CodeSeconds);
            wrong = 0;
            return code;
        }
    }

    public void Cancel()
    {
        lock (this)
            code = null;
    }

    public int SecondsLeft
    {
        get
        {
            lock (this)
                return code == null ? 0 : Math.Max(0, (int)(codeUntil - now()).TotalSeconds);
        }
    }

    // "ok" | "no_code" | "expired" | "wrong"
    public string Try(string attempt)
    {
        lock (this)
        {
            if (code == null)
                return "no_code";
            if (now() >= codeUntil)
            {
                code = null;
                return "expired";
            }
            attempt = attempt ?? "";
            if (attempt.Length > 64)
                attempt = attempt.Substring(0, 64);
            var a = Encoding.UTF8.GetBytes(attempt);
            var b = Encoding.ASCII.GetBytes(code);
            if (a.Length != b.Length || !CryptographicOperations.FixedTimeEquals(a, b))
            {
                if (++wrong >= MaxWrong)
                    code = null;
                return "wrong";
            }
            code = null;
            return "ok";
        }
    }
}

sealed class RemoteDevice
{
    public string id { get; set; }
    public string name { get; set; }
    public string key { get; set; } // the phone's public key (SPKI, base64)
    public bool temp { get; set; } // paired over a free address: gone when phone access stops (the address never comes back)

    public string created { get; set; }
    public string lastSeen { get; set; }
}

static class RemoteCore
{
    public const int MaxDevices = 8,
        MaxReply = 500,
        UnusedDays = 30;

    // a public key the phone sent: exactly one P-256 SPKI, nothing else (null = refused)
    public static string CleanKey(string key)
    {
        if (string.IsNullOrEmpty(key) || key.Length > 200)
            return null;
        try
        {
            using (var e = ECDsa.Create())
            {
                var raw = Convert.FromBase64String(key);
                e.ImportSubjectPublicKeyInfo(raw, out int used);
                if (used != raw.Length || e.KeySize != 256 || e.ExportParameters(false).Curve.Oid.Value != "1.2.840.10045.3.1.7")
                    return null;
                return Convert.ToBase64String(e.ExportSubjectPublicKeyInfo());
            }
        }
        catch
        {
            return null;
        }
    }

    // the phone's signature over this connection (PhoneCrypto.PhoneText)
    public static bool SignatureOk(string key, string text, string sig)
    {
        if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(text) || string.IsNullOrEmpty(sig) || sig.Length > 200)
            return false;
        try
        {
            using (var e = ECDsa.Create())
            {
                e.ImportSubjectPublicKeyInfo(Convert.FromBase64String(key), out _);
                return e.VerifyData(
                    Encoding.UTF8.GetBytes(text),
                    Convert.FromBase64String(sig),
                    HashAlgorithmName.SHA256,
                    DSASignatureFormat.IeeeP1363FixedFieldConcatenation
                );
            }
        }
        catch
        {
            return false;
        }
    }

    // known and used within the last 30 days; a missing, unreadable or future date counts as too old
    public static bool Usable(RemoteDevice d, DateTime now)
    {
        if (d == null || string.IsNullOrEmpty(d.id) || CleanKey(d.key) == null)
            return false;
        if (
            !DateTime.TryParse(
                string.IsNullOrEmpty(d.lastSeen) ? d.created : d.lastSeen,
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal,
                out var t
            )
        )
            return false;
        double days = (now - t).TotalDays;
        return days > -1 && days < UnusedDays;
    }

    static readonly Regex HostRe = new Regex("^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?(\\.[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?)+$");

    // a public name the user typed: a plain DNS name (no scheme, port, path, IP literal or wildcard)
    public static string CleanTunnelHost(string h)
    {
        h = (h ?? "").Trim().ToLowerInvariant();
        if (h.StartsWith("https://"))
            h = h.Substring(8);
        h = h.TrimEnd('/');
        if (h.Length > 253 || !HostRe.IsMatch(h) || Regex.IsMatch(h, "^[0-9.]+$"))
            return null;
        return h;
    }

    // Host header: 127.0.0.1:port / localhost:port, or the tunnel host (no port, or :443)
    public static bool HostOk(string host, int port, string tunnel)
    {
        if (string.IsNullOrEmpty(host))
            return false;
        host = host.Trim().ToLowerInvariant();
        if (host == "127.0.0.1:" + port || host == "localhost:" + port)
            return true;
        return tunnel != null && (host == tunnel || host == tunnel + ":443");
    }

    // Origin header (required on POST and WebSocket): the same origin the page was served from
    public static bool OriginOk(string origin, int port, string tunnel)
    {
        if (string.IsNullOrEmpty(origin))
            return false;
        origin = origin.Trim().ToLowerInvariant();
        if (origin == "http://127.0.0.1:" + port || origin == "http://localhost:" + port)
            return true;
        return tunnel != null && origin == "https://" + tunnel;
    }

    // a short answer in the user's own words: one line, no control or invisible characters, not a Claude
    // command ("!" would run something without asking). null = nothing usable
    public static string CleanReply(string s)
    {
        if (s == null || s.Length > MaxReply)
            return null;
        s = TextClean.Clean(s, MaxReply).Trim();
        return s.Length == 0 || "!/#&".IndexOf(s[0]) >= 0 ? null : s;
    }

    public static string CleanName(string n)
    {
        n = TextClean.Clean(n ?? "", 40).Trim();
        return n.Length == 0 ? "Phone" : n;
    }
}

// devices file: <roaming>\remote-devices.dat = DPAPI(JSON list), with .bak = the same list (a removed phone must not come
// back from the backup when the main file is damaged)
static class RemoteStore
{
    public static string PathOverride; // tests only
    static string FilePath
    {
        get { return PathOverride ?? Path.Combine(Profile.RoamingDir, "remote-devices.dat"); }
    }

    // A damaged file counts as empty. A file that cannot be read right now throws: callers refuse, but no phone is told to
    // forget its key and nothing is overwritten.
    public static List<RemoteDevice> Load()
    {
        Exception busy = null;
        foreach (var f in new[] { FilePath, FilePath + ".bak" })
        {
            try
            {
                if (!File.Exists(f) || new FileInfo(f).Length > 256 * 1024)
                    continue;
                var plain = WorkspaceStore.Unprotect(File.ReadAllBytes(f));
                var l = JsonSerializer.Deserialize<List<RemoteDevice>>(plain);
                if (l == null)
                    continue;
                bool old = l.Exists(d => d != null && d.key == null); // written by an old version: its tokens must not stay on disk
                l.RemoveAll(d => !RemoteCore.Usable(d, DateTime.UtcNow));
                if (old)
                    try
                    {
                        Save(l);
                    }
                    catch { }
                return l;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                busy = ex;
            }
            catch { }
        }
        if (busy != null)
            throw new IOException("the list of phones cannot be read", busy);
        return new List<RemoteDevice>();
    }

    public static void Save(List<RemoteDevice> l)
    {
        string p = FilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(p));
        var sealedList = WorkspaceStore.Protect(JsonSerializer.SerializeToUtf8Bytes(l));
        // the old backup goes first. If a step fails this throws; a caller that removes a phone then calls Wipe
        File.Delete(p + ".bak");
        File.WriteAllBytes(p + ".tmp", sealedList);
        File.Move(p + ".tmp", p, true);
        File.WriteAllBytes(p + ".tmp", sealedList);
        File.Move(p + ".tmp", p + ".bak", true);
    }

    // all phones must pair again
    public static void Wipe()
    {
        File.Delete(FilePath + ".bak");
        File.Delete(FilePath);
    }
}
