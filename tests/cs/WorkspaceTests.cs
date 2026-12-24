using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

// Encrypted workspaces (app\Snapshots.cs). Known-answer vectors: PBKDF2-HMAC-SHA256 from RFC 7914 section 11
// (cross-checked with Python hashlib and Node/OpenSSL), AES-256-GCM test cases 13 and 14 of the GCM specification
// (McGrew & Viega; cross-checked with Node/OpenSSL). Files go to a temp folder, never the real data folder.
static class WorkspaceTests
{
    static string Hex(byte[] b)
    {
        return Convert.ToHexString(b).ToLowerInvariant();
    }

    public static void Run(Action<string, Func<bool>> T)
    {
        Limits(T);
        T(
            "KAT PBKDF2-SHA256 passwd/salt c=1",
            () =>
                Hex(WorkspaceStore.DeriveKey("passwd", Encoding.ASCII.GetBytes("salt"), 1))
                == "55ac046e56e3089fec1691c22544b605f94185216dde0465e68b9d57c20dacbc"
        );
        T(
            "KAT PBKDF2-SHA256 Password/NaCl c=80000",
            () =>
                Hex(
                    Rfc2898DeriveBytes.Pbkdf2(
                        Encoding.ASCII.GetBytes("Password"),
                        Encoding.ASCII.GetBytes("NaCl"),
                        80000,
                        HashAlgorithmName.SHA256,
                        64
                    )
                )
                == "4ddcd8f60b98be21830cee5ef22701f9641a4418d04c0414aeff08876b34ab56a1d425a1225833549adb841b51c9b3176a272bdebba1d078478f62b397f33c8d"
        );
        T(
            "KAT AES-256-GCM TC13 (empty)",
            () =>
            {
                var tag = new byte[16];
                using (var g = new AesGcm(new byte[32], 16))
                    g.Encrypt(new byte[12], new byte[0], new byte[0], tag);
                return Hex(tag) == "530f8afbc74536b9a963b4f1c4cb738b";
            }
        );
        T(
            "KAT AES-256-GCM TC14 (16 zero bytes)",
            () =>
            {
                var tag = new byte[16];
                var ct = new byte[16];
                using (var g = new AesGcm(new byte[32], 16))
                    g.Encrypt(new byte[12], new byte[16], ct, tag);
                return Hex(ct) == "cea7403d4d606b6e074ec5d3baf39d18" && Hex(tag) == "d0d1c8a799996bf0265b98b5d48ab919";
            }
        );

        string dir = Path.Combine(Path.GetTempPath(), "chilli-ws-test-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        WorkspaceStore.DirOverride = dir;
        try
        {
            string raw =
                "{\"tabs\":[{\"kind\":\"claude\",\"cwd\":\"C:\\\\work\",\"name\":\"api\",\"hard\":true,\"group\":\"Release\",\"sid\":\"0f8fad5b-d9cb-469f-a165-70867728950e\"},"
                + "{\"kind\":\"shell\",\"cwd\":\"\\\\\\\\evil\\\\share\",\"cmd\":\"calc.exe\"},{\"kind\":\"powershell -c calc\",\"cwd\":\"C:\\\\x\",\"sid\":\"not-a-guid\"},{\"kind\":\"claude\",\"sid\":\"0f8fad5b-d9cb-469f-a165-70867728950e; calc\"}],"
                + "\"panes\":[{\"d\":\"h\",\"r\":[0.5,0.5],\"c\":[1,2]},{\"d\":\"h\",\"c\":[3,99]}],\"zoom\":{\"font\":16,\"pz\":9},\"strip\":\"top\",\"active\":2,\"run\":\"calc\"}";
            string clean;
            using (var d = JsonDocument.Parse(raw))
                clean = JsonSerializer.Serialize(WorkspaceStore.Clean(d.RootElement));
            T("clean: UNC folder in a saved tab becomes home", () => clean.Contains("\"cwd\":\"\",\"name\"") && !clean.Contains("evil"));
            T("clean: no command field survives", () => !clean.Contains("calc"));
            T(
                "clean: unknown kind becomes shell, bad Claude ids dropped",
                () => !clean.Contains("not-a-guid") && clean.Split("\"sid\"").Length == 2
            );
            T("clean: split with a missing tab dropped, valid split kept", () => clean.Contains("\"c\":[1,2]") && !clean.Contains("99"));
            T(
                "clean: zoom out of range dropped, font kept, strip kept",
                () => clean.Contains("\"font\":16") && !clean.Contains("\"pz\"") && clean.Contains("\"strip\":\"top\"")
            );

            // DPAPI mode round trip
            var f1 = WorkspaceStore.Seal(clean, "Release \u202Eevil", 4, null);
            string back = WorkspaceStore.Open(f1, null, out var h1);
            T("dpapi: round trip", () => back == clean && h1.mode == "dpapi");
            T("dpapi: name cleaned (no bidi override)", () => h1.name == "Release evil");
            T(
                "dpapi: payload not readable in the file",
                () =>
                    Encoding.UTF8.GetString(f1).IndexOf("0f8fad5b", StringComparison.Ordinal) < 0
                    && Encoding.UTF8.GetString(f1).IndexOf("\"group\"", StringComparison.Ordinal) < 0
            );
            // passphrase mode
            var f2 = WorkspaceStore.Seal(clean, "Secret", 4, "correct horse battery");
            T(
                "pass: right passphrase opens",
                () => WorkspaceStore.Open(f2, "correct horse battery", out var h) == clean && h.iter >= 600000
            );
            T(
                "pass: wrong passphrase refused (wrong_pass)",
                () => Code(() => WorkspaceStore.Open(f2, "correct horse batterY", out _)) == "wrong_pass"
            );
            T("pass: no passphrase -> need_pass", () => Code(() => WorkspaceStore.Open(f2, null, out _)) == "need_pass");
            T("pass: passphrase not in the file", () => Encoding.UTF8.GetString(f2).IndexOf("horse", StringComparison.Ordinal) < 0);
            // tampering
            var t1 = (byte[])f2.Clone();
            t1[t1.Length - 20] ^= 1;
            T("tampered ciphertext refused", () => Code(() => WorkspaceStore.Open(t1, "correct horse battery", out _)) != null);
            var t2 = (byte[])f1.Clone();
            int nat = Encoding.Latin1.GetString(t2).IndexOf("Release evil", StringComparison.Ordinal);
            t2[nat + 11] = (byte)'x';
            T("tampered header (renamed in the file) refused", () => Code(() => WorkspaceStore.Open(t2, null, out _)) != null);
            var hs = Encoding.UTF8.GetString(f2);
            int at = hs.IndexOf("\"iter\":600000", StringComparison.Ordinal);
            var t3 = (byte[])f2.Clone();
            var lowered = Encoding.ASCII.GetBytes("\"iter\":100000");
            Buffer.BlockCopy(lowered, 0, t3, at, lowered.Length);
            T(
                "lowered iteration count refused (header is authenticated + minimum)",
                () => at > 0 && Code(() => WorkspaceStore.Open(t3, "correct horse battery", out _)) == "damaged"
            );
            T("truncated file refused", () => Code(() => WorkspaceStore.Open(new byte[] { 69, 77, 87, 83, 1 }, null, out _)) == "damaged");
            T(
                "not a workspace file refused",
                () =>
                    Code(() => WorkspaceStore.Open(Encoding.UTF8.GetBytes("{\"tabs\":[]}" + new string(' ', 40)), null, out _)) == "damaged"
            );
            // files
            string id = WorkspaceStore.NewId();
            WorkspaceStore.Write(id, f1);
            WorkspaceStore.Write(id, f2);
            T("write keeps a .bak of the previous version", () => File.Exists(Path.Combine(dir, id + ".emws.bak")));
            File.WriteAllText(Path.Combine(dir, id + ".emws"), "garbage");
            T("damaged file: read falls back to .bak", () => WorkspaceStore.ReadHeader(WorkspaceStore.Read(id), out _).mode == "dpapi");
            T("list shows the workspace", () => JsonSerializer.Serialize(WorkspaceStore.List()).Contains(id));
            T(
                "ids are checked (no path tricks)",
                () => Code(() => WorkspaceStore.PathOf("..\\..\\x")) == "bad_request" && !WorkspaceStore.ValidId("0123456789abcdeF")
            );
            WorkspaceStore.Delete(id);
            T(
                "delete removes file and .bak",
                () => !File.Exists(Path.Combine(dir, id + ".emws")) && !File.Exists(Path.Combine(dir, id + ".emws.bak"))
            );
        }
        finally
        {
            WorkspaceStore.DirOverride = null;
            try
            {
                Directory.Delete(dir, true);
            }
            catch { }
        }
    }

    static string Code(Action a)
    {
        try
        {
            a();
            return null;
        }
        catch (WsError e)
        {
            return e.Code;
        }
        catch (Exception e)
        {
            return "other:" + e.GetType().Name;
        }
    }

    static string Code(Func<object> a)
    {
        try
        {
            a();
            return null;
        }
        catch (WsError e)
        {
            return e.Code;
        }
        catch (Exception e)
        {
            return "other:" + e.GetType().Name;
        }
    }

    static void Limits(Action<string, Func<bool>> T)
    {
        T(
            "workspace id refuses a trailing newline",
            () => !WorkspaceStore.ValidId("0123456789abcdef\n") && WorkspaceStore.ValidId("0123456789abcdef")
        );
        // Passphrase minimum enforced by the host, not only by the page
        T(
            "workspace: Seal refuses a passphrase under 10 characters",
            () =>
            {
                try
                {
                    WorkspaceStore.Seal("{}", "x", 0, "short");
                    return false;
                }
                catch (WsError e)
                {
                    return e.Message.Contains("10");
                }
            }
        );
    }
}
