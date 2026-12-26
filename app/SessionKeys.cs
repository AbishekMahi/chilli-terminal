using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;

// A secret for each session, in its variable CHILLI_SESSION_KEY. The window finds the session of a calling program by the
// parents of the process. A program that left its parents cannot be found that way: it has to show the key, else it could name
// any session as its own. Only a hash is kept, so a window that starts again still knows the keys of running sessions.
// The key goes to the session host with the start of the session and from there into the variables of the shell: never on a
// command line or into a file, where other programs could read it. A session host of an older version does not pass it on; its
// sessions have no key, and Has is false for them.
sealed class SessionKeys
{
    public const string Var = "CHILLI_SESSION_KEY";
    const int KeyBytes = 24,
        MaxSessions = 2000,
        Unknown = 0, // this entry says that an earlier table was lost
        ReadTries = 5,
        ReadWaitMs = 40;

    readonly object gate = new object();
    readonly string file;
    readonly Dictionary<int, string> hashes = new Dictionary<int, string>();

    public SessionKeys(string localDir)
    {
        file = Path.Combine(localDir, "session-keys.json");
        if (!File.Exists(file))
            return;
        try
        {
            using (var d = JsonDocument.Parse(Read()))
                foreach (var p in d.RootElement.EnumerateObject())
                    hashes[int.Parse(p.Name)] = p.Value.GetString();
        }
        catch
        {
            hashes[Unknown] = ""; // from now on every session has to show a key, also after the next start
        }
    }

    string Read()
    {
        for (int i = 1; ; i++)
            try
            {
                return File.ReadAllText(file);
            }
            catch (IOException) when (i < ReadTries)
            {
                Thread.Sleep(ReadWaitMs); // a virus scanner has it open for a moment
            }
    }

    static string Hash(string key)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
    }

    // Must a program that cannot be traced show the key of this session?
    public bool Has(int id)
    {
        lock (gate)
            return hashes.ContainsKey(Unknown) || hashes.Count >= MaxSessions || hashes.ContainsKey(id);
    }

    // the session of a key, 0 for none
    public int Of(string key)
    {
        if (string.IsNullOrEmpty(key) || key.Length != KeyBytes * 2)
            return 0;
        byte[] h = Encoding.ASCII.GetBytes(Hash(key));
        lock (gate)
            foreach (var kv in hashes)
                if (CryptographicOperations.FixedTimeEquals(h, Encoding.ASCII.GetBytes(kv.Value ?? "")))
                    return kv.Key;
        return 0;
    }

    // A new key for a session that starts; the one before is void. Null when it cannot be kept.
    public string New(int id)
    {
        if (id <= 0)
            return null;
        string key = Convert.ToHexString(RandomNumberGenerator.GetBytes(KeyBytes));
        lock (gate)
        {
            hashes[id] = Hash(key);
            if (Save())
                return key;
            hashes.Remove(id);
            return null;
        }
    }

    public void Forget(int id)
    {
        lock (gate)
            if (hashes.Remove(id))
                Save();
    }

    bool Save()
    {
        try
        {
            Os.PrivateDir(Path.GetDirectoryName(file));
            SafeFile.WriteAtomic(file, JsonSerializer.Serialize(hashes.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value)));
            return true;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            return false;
        }
    }
}
