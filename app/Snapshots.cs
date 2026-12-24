using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

// Encrypted workspaces: saved sets of tabs, groups and split layouts.
// File workspaces/<16 hex>.emws, with the previous version as .bak:
//   "EMWS" | version 1 | header length (uint32 LE) | header JSON | AES-256-GCM ciphertext | 16-byte tag
// Everything before the ciphertext is authenticated too, so an edited header breaks the tag. The key is random and
// sealed for this user account (mode "dpapi"), or made from a passphrase with PBKDF2 (mode "pass"). Names, tab counts
// and times are readable without the key. The content is cleaned on save and on open, and holds no command line.
sealed class WsError : Exception
{
    public readonly string Code;

    public WsError(string code, string msg)
        : base(msg)
    {
        Code = code;
    }
}

static class WorkspaceStore
{
    public const int MinIter = 600000,
        MaxIter = 5000000,
        MaxFile = 4 * 1024 * 1024,
        MaxHeader = 16 * 1024,
        MaxTabs = 64;

    // the same number as in web/workspaces.js
    public const int MinPass = 10;
    const int MaxPanes = 16;

    const byte FileVersion = 1;
    const int FixedPrefix = 9, // magic, version and header length
        KeySize = 32,
        NonceSize = 12,
        SaltSize = 16,
        TagSize = 16;
    static readonly byte[] Magic = Encoding.ASCII.GetBytes("EMWS");
    const string Entropy = "Chilli.workspaces.v1";

    // \z, not $: a trailing newline must not pass
    static readonly Regex IdRe = new Regex("^[0-9a-f]{16}\\z");
    public static string DirOverride; // tests only
    public static string Dir => DirOverride ?? Path.Combine(Profile.RoamingDir, "workspaces");

    public static bool ValidId(string id)
    {
        return id != null && IdRe.IsMatch(id);
    }

    public static string NewId()
    {
        return Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
    }

    // ---- Data sealed for this user account ----
    public static byte[] Protect(byte[] d) =>
        LauncherSeal.Lock(d, Entropy)
        ?? throw new WsError("dpapi", Os.Say("Windows could not protect the key", "the key of this Mac user account could not be made"));

    public static byte[] Unprotect(byte[] d) =>
        LauncherSeal.Unlock(d, Entropy)
        ?? throw new WsError(
            "wrong_user",
            Os.Say(
                "this workspace was saved by another Windows user or on another PC",
                "this workspace was saved by another user account or on another computer"
            )
        );

    public static byte[] DeriveKey(string pass, byte[] salt, int iter)
    {
        var pw = Encoding.UTF8.GetBytes(pass);
        try
        {
            return Rfc2898DeriveBytes.Pbkdf2(pw, salt, iter, HashAlgorithmName.SHA256, KeySize);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pw);
        }
    }

    // ---- File format ----
    public sealed class Header
    {
        public int v { get; set; } = 1;
        public string mode { get; set; }
        public string name { get; set; }
        public int count { get; set; }
        public string created { get; set; }
        public string updated { get; set; }
        public int iter { get; set; }
        public string salt { get; set; }
        public string nonce { get; set; }
        public string wkey { get; set; }
    }

    // payloadJson must already be clean (see Clean). No passphrase = sealed for this user account.
    public static byte[] Seal(string payloadJson, string name, int count, string pass, string created = null, int iter = MinIter)
    {
        if (!string.IsNullOrEmpty(pass) && pass.Length < MinPass)
            throw new WsError("weak_pass", "a passphrase needs at least " + MinPass + " characters");
        var h = new Header
        {
            name = CleanName(name),
            count = count,
            created = created ?? DateTime.UtcNow.ToString("o"),
            updated = DateTime.UtcNow.ToString("o"),
        };
        byte[] key;
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        if (string.IsNullOrEmpty(pass))
        {
            key = RandomNumberGenerator.GetBytes(KeySize);
            h.mode = "dpapi";
            h.wkey = Convert.ToBase64String(Protect(key));
        }
        else
        {
            if (iter < MinIter || iter > MaxIter)
                throw new WsError("bad_request", "iterations out of range");
            var salt = RandomNumberGenerator.GetBytes(SaltSize);
            h.mode = "pass";
            h.iter = iter;
            h.salt = Convert.ToBase64String(salt);
            key = DeriveKey(pass, salt, iter);
        }
        h.nonce = Convert.ToBase64String(nonce);
        try
        {
            var hb = JsonSerializer.SerializeToUtf8Bytes(h);
            var prefix = new byte[FixedPrefix + hb.Length];
            Magic.CopyTo(prefix, 0);
            prefix[4] = FileVersion;
            BitConverter.GetBytes((uint)hb.Length).CopyTo(prefix, 5);
            hb.CopyTo(prefix, FixedPrefix);
            var pt = Encoding.UTF8.GetBytes(payloadJson);
            var ct = new byte[pt.Length];
            var tag = new byte[TagSize];
            using (var g = new AesGcm(key, TagSize))
                g.Encrypt(nonce, pt, ct, tag, prefix);
            var res = new byte[prefix.Length + ct.Length + TagSize];
            prefix.CopyTo(res, 0);
            ct.CopyTo(res, prefix.Length);
            tag.CopyTo(res, prefix.Length + ct.Length);
            if (res.Length > MaxFile)
                throw new WsError("too_large", "workspace is too large");
            return res;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    public static Header ReadHeader(byte[] file, out int prefixLen)
    {
        prefixLen = 0;
        if (file == null || file.Length < FixedPrefix + 2 + TagSize || file.Length > MaxFile)
            throw new WsError("damaged", "not a workspace file (size)");
        for (int i = 0; i < 4; i++)
            if (file[i] != Magic[i])
                throw new WsError("damaged", "not a workspace file");
        if (file[4] != FileVersion)
            throw new WsError("damaged", "workspace file from a newer Chilli");
        uint hl = BitConverter.ToUInt32(file, 5);
        if (hl < 2 || hl > MaxHeader || FixedPrefix + hl + TagSize > file.Length)
            throw new WsError("damaged", "workspace header is damaged");
        prefixLen = FixedPrefix + (int)hl;
        Header h;
        try
        {
            h = JsonSerializer.Deserialize<Header>(new ReadOnlySpan<byte>(file, FixedPrefix, (int)hl));
        }
        catch
        {
            throw new WsError("damaged", "workspace header is damaged");
        }
        if (h == null || h.v != 1 || (h.mode != "dpapi" && h.mode != "pass") || h.nonce == null)
            throw new WsError("damaged", "workspace header is damaged");
        return h;
    }

    static byte[] FromBase64(string text)
    {
        try
        {
            return Convert.FromBase64String(text ?? "");
        }
        catch (FormatException)
        {
            throw new WsError("damaged", "workspace header is damaged");
        }
    }

    public static string Open(byte[] file, string pass, out Header h)
    {
        h = ReadHeader(file, out int pl);
        byte[] nonce = FromBase64(h.nonce),
            key;
        if (nonce.Length != NonceSize)
            throw new WsError("damaged", "workspace header is damaged");
        if (h.mode == "dpapi")
        {
            key = Unprotect(FromBase64(h.wkey));
            if (key.Length != KeySize)
                throw new WsError("damaged", "workspace key is damaged");
        }
        else
        {
            if (string.IsNullOrEmpty(pass))
                throw new WsError("need_pass", "this workspace needs its passphrase");
            if (h.iter < MinIter || h.iter > MaxIter)
                throw new WsError("damaged", "workspace header is damaged (iterations)");
            byte[] salt = FromBase64(h.salt);
            if (salt.Length < SaltSize)
                throw new WsError("damaged", "workspace header is damaged (salt)");
            key = DeriveKey(pass, salt, h.iter);
        }
        try
        {
            int cl = file.Length - pl - TagSize;
            var ct = new byte[cl];
            Buffer.BlockCopy(file, pl, ct, 0, cl);
            var tag = new byte[TagSize];
            Buffer.BlockCopy(file, file.Length - TagSize, tag, 0, TagSize);
            var prefix = new byte[pl];
            Buffer.BlockCopy(file, 0, prefix, 0, pl);
            var pt = new byte[cl];
            try
            {
                using (var g = new AesGcm(key, TagSize))
                    g.Decrypt(nonce, ct, tag, pt, prefix);
            }
            catch (CryptographicException)
            {
                throw new WsError(
                    h.mode == "pass" ? "wrong_pass" : "damaged",
                    h.mode == "pass" ? "wrong passphrase, or the file was changed" : "the file was changed or is damaged"
                );
            }
            return Encoding.UTF8.GetString(pt);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    // ---- Content, cleaned on save and on open ----
    public static string CleanName(string n)
    {
        n = TextClean.Clean(n ?? "", 80).Trim();
        return n.Length == 0 ? "Workspace" : n;
    }

    static readonly string[] Strips = { "left", "top", "bottom", "right" };

    public static Dictionary<string, object> Clean(JsonElement p)
    {
        var tabs = new List<object>();
        if (p.ValueKind != JsonValueKind.Object || !p.TryGetProperty("tabs", out var ta) || ta.ValueKind != JsonValueKind.Array)
            throw new WsError("bad_request", "no tabs");
        foreach (var t in ta.EnumerateArray())
        {
            if (tabs.Count >= MaxTabs)
                break;
            if (t.ValueKind != JsonValueKind.Object)
                continue;
            string kind = S(t, "kind") == "claude" ? "claude" : "shell";
            string cwd = S(t, "cwd");
            if (!SafePath.IsLocalDrivePath(cwd))
                cwd = "";
            string name = TextClean.Clean(S(t, "name"), 256),
                group = TextClean.Clean(S(t, "group"), 64).Trim();
            string sid = S(t, "sid");
            if (kind != "claude" || !ClaudeArgs.IsGuid(sid))
                sid = null;
            var o = new Dictionary<string, object>
            {
                ["kind"] = kind,
                ["cwd"] = cwd,
                ["name"] = name,
                ["hard"] = t.TryGetProperty("hard", out var hv) && hv.ValueKind == JsonValueKind.True,
            };
            if (group.Length > 0)
                o["group"] = group;
            if (sid != null)
                o["sid"] = sid;
            tabs.Add(o);
        }
        if (tabs.Count == 0)
            throw new WsError("bad_request", "a workspace needs at least one tab");
        var panes = new List<object>();
        if (p.TryGetProperty("panes", out var pa) && pa.ValueKind == JsonValueKind.Array)
            foreach (var v in pa.EnumerateArray())
            {
                if (panes.Count >= MaxPanes)
                    break;
                var c = PaneLayout.Clean(v);
                if (c == null || !LeavesWithin(c, tabs.Count))
                    continue;
                panes.Add(c);
            }
        var res = new Dictionary<string, object> { ["tabs"] = tabs, ["panes"] = panes };
        if (
            p.TryGetProperty("active", out var av)
            && av.ValueKind == JsonValueKind.Number
            && av.TryGetInt32(out int ai)
            && ai >= 1
            && ai <= tabs.Count
        )
            res["active"] = ai;
        if (p.TryGetProperty("zoom", out var zv) && zv.ValueKind == JsonValueKind.Object)
        {
            var z = new Dictionary<string, object>();
            if (
                zv.TryGetProperty("font", out var fv)
                && fv.ValueKind == JsonValueKind.Number
                && fv.TryGetDouble(out double f)
                && f >= 9
                && f <= 30
            )
                z["font"] = Math.Round(f);
            if (
                zv.TryGetProperty("pz", out var pv)
                && pv.ValueKind == JsonValueKind.Number
                && pv.TryGetDouble(out double pz)
                && pz >= 0.7
                && pz <= 1.7
            )
                z["pz"] = Math.Round(pz, 2);
            if (z.Count > 0)
                res["zoom"] = z;
        }
        string strip = S(p, "strip");
        if (Array.IndexOf(Strips, strip) >= 0)
            res["strip"] = strip;
        return res;
    }

    static string S(JsonElement e, string k)
    {
        return e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    }

    static bool LeavesWithin(object node, int n)
    {
        if (node is int i)
            return i >= 1 && i <= n;
        if (node is Dictionary<string, object> d && d["c"] is List<object> kids)
        {
            foreach (var k in kids)
                if (!LeavesWithin(k, n))
                    return false;
            return true;
        }
        return false;
    }

    // ---- Files ----
    public static string PathOf(string id)
    {
        if (!ValidId(id))
            throw new WsError("bad_request", "bad workspace id");
        return Path.Combine(Dir, id + ".emws");
    }

    public static void Write(string id, byte[] bytes)
    {
        string p = PathOf(id);
        Directory.CreateDirectory(Dir);
        string tmp = p + ".tmp";
        File.WriteAllBytes(tmp, bytes);
        if (File.Exists(p))
            File.Replace(tmp, p, p + ".bak", true);
        else
            File.Move(tmp, p);
    }

    // The file, or its .bak when the file is missing or damaged.
    public static byte[] Read(string id)
    {
        string p = PathOf(id);
        foreach (var f in new[] { p, p + ".bak" })
        {
            try
            {
                if (!File.Exists(f) || new FileInfo(f).Length > MaxFile)
                    continue;
                var b = File.ReadAllBytes(f);
                ReadHeader(b, out _);
                return b;
            }
            catch { }
        }
        throw new WsError("not_found", "workspace not found");
    }

    public static void Delete(string id)
    {
        string p = PathOf(id);
        foreach (var f in new[] { p, p + ".bak", p + ".tmp" })
            try
            {
                File.Delete(f);
            }
            catch { }
    }

    public static List<object> List()
    {
        var res = new List<object>();
        if (!Directory.Exists(Dir))
            return res;
        foreach (var f in Directory.GetFiles(Dir, "*.emws"))
        {
            string id = Path.GetFileNameWithoutExtension(f);
            if (!ValidId(id))
                continue;
            try
            {
                var h = ReadHeader(Read(id), out _);
                res.Add(
                    new
                    {
                        id,
                        name = CleanName(h.name),
                        mode = h.mode,
                        count = Math.Max(0, Math.Min(MaxTabs, h.count)),
                        updated = h.updated,
                    }
                );
            }
            catch
            {
                res.Add(
                    new
                    {
                        id,
                        name = "(damaged file)",
                        mode = "damaged",
                        count = 0,
                        updated = "",
                    }
                );
            }
        }
        return res;
    }
}
