using System;
using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text;

// End-to-end encryption between the phone page (web/remote-phone/phone.js, WebCrypto) and this window, so the
// relay in between sees nothing. Standard parts only: ECDH P-256, ECDSA P-256 / SHA-256, HKDF-SHA-256, AES-256-GCM.
//   phone -> PC  {v, e}          a fresh ECDH key
//   PC -> phone  {e, k, sig}     a fresh ECDH key, the PC's public signing key, signature over the transcript
//   then binary frames: AES-GCM, one key per direction, nonce = message number (never sent; a wrong order cannot decrypt)
// The first frame of the phone carries its own signature over the same transcript. See docs/PHONE-ANYWHERE-DESIGN.txt.
static class PhoneCrypto
{
    public const int Version = 2;

    public static string B64(byte[] b)
    {
        return Convert.ToBase64String(b);
    }

    public static string Url64(byte[] b)
    {
        return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public static string Pin(byte[] spki)
    {
        return Url64(SHA256.HashData(spki));
    }

    // everything both sides must agree on: purpose + version, page address, both fresh keys, the PC's key
    public static string Transcript(string origin, string ePhone, string ePc, string pcKey)
    {
        return "chilli-phone-v" + Version + "\n" + (origin ?? "").Trim().ToLowerInvariant() + "\n" + ePhone + "\n" + ePc + "\n" + pcKey;
    }

    public static byte[] SignPc(ECDsa key, string transcript)
    {
        return key.SignData(
            Encoding.UTF8.GetBytes("pc\n" + transcript),
            HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation
        );
    }

    // who = the phone's id, or "pair" when it is new
    public static string PhoneText(string transcript, string who)
    {
        return "phone\n" + transcript + "\n" + who;
    }

    // the phone's fresh key as WebCrypto exports it ("raw": 04 x y); .NET refuses a point that is not on the curve
    public static ECDiffieHellman ReadPoint(string b64)
    {
        var raw = Convert.FromBase64String(b64);
        if (raw.Length != 65 || raw[0] != 4)
            throw new CryptographicException("bad key");
        return ECDiffieHellman.Create(
            new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = raw[1..33], Y = raw[33..65] },
            }
        );
    }

    public static string WritePoint(ECDiffieHellman k)
    {
        var q = k.ExportParameters(false).Q;
        var raw = new byte[65];
        raw[0] = 4;
        q.X.CopyTo(raw, 1);
        q.Y.CopyTo(raw, 33);
        return B64(raw);
    }

    // (phone -> PC key, PC -> phone key)
    public static (byte[] up, byte[] down) Keys(ECDiffieHellman mine, ECDiffieHellman theirs, string transcript)
    {
        using (var pub = theirs.PublicKey)
        {
            var secret = mine.DeriveRawSecretAgreement(pub);
            var salt = SHA256.HashData(Encoding.UTF8.GetBytes(transcript));
            try
            {
                return (
                    HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, salt, Encoding.ASCII.GetBytes("chilli phone to pc")),
                    HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, salt, Encoding.ASCII.GetBytes("chilli pc to phone"))
                );
            }
            finally
            {
                CryptographicOperations.ZeroMemory(secret);
            }
        }
    }

    // one direction. Not thread-safe: one reader and one writer each
    public sealed class Half : IDisposable
    {
        readonly AesGcm gcm;
        ulong n;

        public Half(byte[] key)
        {
            gcm = new AesGcm(key, 16);
            CryptographicOperations.ZeroMemory(key);
        }

        byte[] Nonce()
        {
            if (n == ulong.MaxValue)
                throw new CryptographicException("used up");
            var x = new byte[12];
            BinaryPrimitives.WriteUInt64BigEndian(x.AsSpan(4), n++);
            return x;
        }

        public byte[] Seal(byte[] plain)
        {
            var o = new byte[plain.Length + 16];
            gcm.Encrypt(Nonce(), plain, o.AsSpan(0, plain.Length), o.AsSpan(plain.Length));
            return o;
        }

        // throws when the message was changed, repeated, dropped before or belongs to another connection
        public byte[] Open(byte[] frame)
        {
            if (frame.Length < 16)
                throw new CryptographicException("short");
            var o = new byte[frame.Length - 16];
            gcm.Decrypt(Nonce(), frame.AsSpan(0, o.Length), frame.AsSpan(o.Length), o);
            return o;
        }

        public void Dispose()
        {
            gcm.Dispose();
        }
    }
}

// this PC's own signing key: <roaming>\remote-key.dat = DPAPI(PKCS#8). Lost or damaged = a new one, phones pair again.
static class PhonePcKey
{
    public static string PathOverride; // tests only
    static string FilePath
    {
        get { return PathOverride ?? Path.Combine(Profile.RoamingDir, "remote-key.dat"); }
    }

    public static ECDsa Load()
    {
        var k = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        try
        {
            if (File.Exists(FilePath) && new FileInfo(FilePath).Length < 8192)
            {
                k.ImportPkcs8PrivateKey(WorkspaceStore.Unprotect(File.ReadAllBytes(FilePath)), out _);
                if (k.KeySize == 256)
                    return k;
            }
        }
        catch { }
        k.Dispose();
        k = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
        File.WriteAllBytes(FilePath + ".tmp", WorkspaceStore.Protect(k.ExportPkcs8PrivateKey()));
        File.Move(FilePath + ".tmp", FilePath, true);
        return k;
    }
}
