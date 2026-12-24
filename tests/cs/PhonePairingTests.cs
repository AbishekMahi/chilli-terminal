using System;
using System.Collections.Generic;
using System.IO;

// Phone access without the network (app\RemoteCore.cs): pairing codes, device keys, Host/Origin, device store.
static class PhonePairingTests
{
    public static void Run(Action<string, Func<bool>> T)
    {
        var t0 = new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);
        var now = t0;
        var p = new RemotePairing(() => now);
        T("pair: no code yet", () => p.Try("123456") == "no_code");
        string c = p.NewCode();
        T(
            "pair: code is 128 random bits",
            () => System.Text.RegularExpressions.Regex.IsMatch(c, @"^[\w-]{22}\z") && p.NewCode() != c && (c = p.NewCode()) != null
        );
        T("pair: right code once", () => p.Try(c) == "ok");
        T("pair: single use", () => p.Try(c) == "no_code");
        c = p.NewCode();
        now = t0.AddSeconds(120);
        T("pair: expires after 2 minutes", () => p.Try(c) == "expired" && p.Try(c) == "no_code");
        now = t0;
        string old = p.NewCode();
        c = p.NewCode();
        T("pair: a new code replaces the old one", () => p.Try(old) == "wrong");
        T(
            "pair: 19 wrong tries leave the right one working, 20 cancel the code",
            () =>
            {
                for (int i = 0; i < 18; i++)
                    if (p.Try(old) != "wrong")
                        return false;
                if (p.Try(c) != "ok")
                    return false; // 18 + the one above
                c = p.NewCode();
                for (int i = 0; i < 20; i++)
                    p.Try(old);
                return p.Try(c) == "no_code";
            }
        );
        c = p.NewCode();
        T(
            "pair: other lengths and junk refused",
            () =>
                p.Try(c + "2") == "wrong"
                && p.Try("") == "wrong"
                && p.Try(null) == "wrong"
                && p.Try(new string('9', 5000)) == "wrong"
                && p.Try(c.Substring(1)) == "wrong"
        );
        p.Cancel();
        T("pair: cancelled code is gone", () => p.Try(c) == "no_code");

        var ka = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        var kb = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        var k384 = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP384);
        string Pub(System.Security.Cryptography.ECDsa e) => Convert.ToBase64String(e.ExportSubjectPublicKeyInfo());
        string Sig(System.Security.Cryptography.ECDsa e, string text) =>
            Convert.ToBase64String(
                e.SignData(System.Text.Encoding.UTF8.GetBytes(text), System.Security.Cryptography.HashAlgorithmName.SHA256)
            );
        string stamp = DateTime.UtcNow.ToString("o");
        var devs = new List<RemoteDevice>
        {
            new RemoteDevice
            {
                id = "a",
                key = Pub(ka),
                created = stamp,
            },
            new RemoteDevice
            {
                id = "b",
                key = Pub(kb),
                created = stamp,
            },
        };
        string txt = PhoneCrypto.PhoneText(PhoneCrypto.Transcript("https://pc.example.com", "e1", "e2", "k"), "a"),
            good = Sig(ka, txt);
        T(
            "key: only a P-256 public key",
            () =>
                RemoteCore.CleanKey(Pub(ka)) == Pub(ka)
                && RemoteCore.CleanKey(Pub(k384)) == null
                && RemoteCore.CleanKey(null) == null
                && RemoteCore.CleanKey("AAAA") == null
                && RemoteCore.CleanKey("%%") == null
                && RemoteCore.CleanKey(Convert.ToBase64String(ka.ExportPkcs8PrivateKey())) == null
        );
        T(
            "key: right signature; other text, other phone, junk refused",
            () =>
                RemoteCore.SignatureOk(devs[0].key, txt, good)
                && !RemoteCore.SignatureOk(devs[0].key, txt + " ", good)
                && !RemoteCore.SignatureOk(devs[1].key, txt, good)
                && !RemoteCore.SignatureOk(null, txt, good)
                && !RemoteCore.SignatureOk(devs[0].key, txt, "")
                && !RemoteCore.SignatureOk(devs[0].key, txt, "@@")
                && !RemoteCore.SignatureOk(devs[0].key, txt, new string('A', 86) + "==")
        );
        T(
            "reply: one short line, no control or invisible characters",
            () =>
                RemoteCore.CleanReply("  yes, go on ") == "yes, go on"
                && RemoteCore.CleanReply(new string('a', 501)) == null
                && RemoteCore.CleanReply(" ") == null
                && RemoteCore.CleanReply(null) == null
                && RemoteCore.CleanReply(" !del x") == null
                && RemoteCore.CleanReply("/clear") == null
                && !System.Text.RegularExpressions.Regex.IsMatch(
                    RemoteCore.CleanReply("a\rb\nc\u001b[Ad\u0003\u202ee\u2028f") ?? "",
                    "[\\x00-\\x1f\\u202e\\u2028]"
                )
        );
        RemoteDevice At(double days) =>
            new RemoteDevice
            {
                id = "x",
                key = Pub(ka),
                created = stamp,
                lastSeen = DateTime.UtcNow.AddDays(-days).ToString("o"),
            };
        T(
            "device: unused for 30 days, no date, future date = forgotten",
            () =>
                RemoteCore.Usable(At(29), DateTime.UtcNow)
                && !RemoteCore.Usable(At(30.1), DateTime.UtcNow)
                && !RemoteCore.Usable(At(-3), DateTime.UtcNow)
                && !RemoteCore.Usable(new RemoteDevice { id = "x", key = Pub(ka) }, DateTime.UtcNow)
                && !RemoteCore.Usable(
                    new RemoteDevice
                    {
                        id = "x",
                        key = Pub(ka),
                        created = "soon",
                    },
                    DateTime.UtcNow
                )
        );

        T(
            "host: loopback with the right port",
            () => RemoteCore.HostOk("127.0.0.1:47821", 47821, null) && RemoteCore.HostOk("LOCALHOST:47821", 47821, null)
        );
        T(
            "host: other ports / names refused (DNS rebinding)",
            () =>
                !RemoteCore.HostOk("127.0.0.1:80", 47821, null)
                && !RemoteCore.HostOk("evil.example:47821", 47821, null)
                && !RemoteCore.HostOk("", 47821, null)
                && !RemoteCore.HostOk("127.0.0.1", 47821, null)
        );
        T(
            "host: tunnel name only when set",
            () =>
                RemoteCore.HostOk("pc.tail.ts.net", 47821, "pc.tail.ts.net")
                && !RemoteCore.HostOk("pc.tail.ts.net", 47821, null)
                && !RemoteCore.HostOk("x.pc.tail.ts.net", 47821, "pc.tail.ts.net")
        );
        T(
            "origin: same origin only",
            () =>
                RemoteCore.OriginOk("http://127.0.0.1:47821", 47821, null)
                && !RemoteCore.OriginOk("http://evil.example", 47821, null)
                && !RemoteCore.OriginOk(null, 47821, null)
                && !RemoteCore.OriginOk("null", 47821, null)
                && RemoteCore.OriginOk("https://pc.tail.ts.net", 47821, "pc.tail.ts.net")
                && !RemoteCore.OriginOk("http://pc.tail.ts.net", 47821, "pc.tail.ts.net")
        );
        T(
            "tunnel host: plain names only",
            () =>
                RemoteCore.CleanTunnelHost("https://PC.tail.ts.net/") == "pc.tail.ts.net"
                && RemoteCore.CleanTunnelHost("pc.example.com:8443") == null
                && RemoteCore.CleanTunnelHost("*.example.com") == null
                && RemoteCore.CleanTunnelHost("10.0.0.1") == null
                && RemoteCore.CleanTunnelHost("localhost") == null
                && RemoteCore.CleanTunnelHost("a.com/path") == null
        );
        T(
            "device name cleaned",
            () => RemoteCore.CleanName("My‮phone\u0007") == "Myphone " || RemoteCore.CleanName("My‮phone\u0007").StartsWith("Myphone")
        );

        string f = Path.Combine(Path.GetTempPath(), "chilli-remote-test-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".dat");
        RemoteStore.PathOverride = f;
        try
        {
            RemoteStore.Save(devs);
            T("store: sealed (no id or key in clear)", () => File.ReadAllText(f).IndexOf(devs[1].key, StringComparison.Ordinal) < 0);
            T("store: round trip", () => RemoteStore.Load().Count == 2);
            File.WriteAllText(f, "garbage");
            T("store: damaged file falls back to .bak", () => RemoteStore.Load().Count == 2);
            RemoteStore.Save(new List<RemoteDevice> { devs[0] });
            File.WriteAllText(f, "garbage");
            T(
                "store: a removed phone does not come back from .bak",
                () => RemoteStore.Load().Count == 1 && RemoteStore.Load()[0].id == "a"
            );
            File.WriteAllBytes(
                f,
                WorkspaceStore.Protect(
                    System.Text.Encoding.UTF8.GetBytes(
                        "[{\"id\":\"o\",\"name\":\"old\",\"hash\":\""
                            + new string('a', 64)
                            + "\",\"canType\":true,\"created\":\""
                            + stamp
                            + "\"}]"
                    )
                )
            );
            T("store: a phone of an older version (token) is not loaded", () => RemoteStore.Load().Count == 0);
            T(
                "store: and its token is wiped from both files",
                () =>
                {
                    foreach (var x in new[] { f, f + ".bak" })
                        if (System.Text.Encoding.UTF8.GetString(WorkspaceStore.Unprotect(File.ReadAllBytes(x))) != "[]")
                            return false;
                    return true;
                }
            );
        }
        finally
        {
            RemoteStore.PathOverride = null;
            foreach (var x in new[] { f, f + ".bak", f + ".tmp" })
                try
                {
                    File.Delete(x);
                }
                catch { }
        }
    }
}
