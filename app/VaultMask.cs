using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

// Takes the values of saved keys out of text before an agent reads it: the answer of a service, and what a command prints
// (also in pieces). It stops a key that is printed by accident. A program that changes the value first can still print it.
sealed class VaultMask
{
    const int Shortest = 6; // shorter values stand in normal text too

    // by first character, the longest first: a key can be the start of another one
    readonly Dictionary<char, List<(string value, string name)>> secrets;
    string held = "";

    public VaultMask(IEnumerable<KeyValuePair<string, string>> keys)
    {
        var all = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var k in keys)
        foreach (string line in new[] { k.Value }.Concat(k.Value.Split('\n').Select(l => l.Trim('\r'))))
        {
            if (line.Length < Shortest)
                continue;
            string base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(line));
            foreach (string form in new[] { line, Uri.EscapeDataString(line), base64, base64.TrimEnd('='), JsonForm(line), JsonForm(line).Replace("/", "\\/") })
                all.TryAdd(form, "[" + k.Key + "]");
        }
        secrets = all.GroupBy(s => s.Key[0])
            .ToDictionary(g => g.Key, g => g.Select(s => (s.Key, s.Value)).OrderByDescending(s => s.Key.Length).ToList());
    }

    static string JsonForm(string text) => text.Replace("\\", "\\\\").Replace("\"", "\\\"");

    public string Clean(string text)
    {
        return Scan(text, true, out _);
    }

    // One piece of a stream. What could be the start of a key waits for the next piece
    public string Next(string piece)
    {
        string done = Scan(held + piece, false, out string rest);
        held = rest;
        return done;
    }

    public string End()
    {
        string rest = Scan(held, true, out _);
        held = "";
        return rest;
    }

    string Scan(string text, bool last, out string rest)
    {
        rest = "";
        var done = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; )
        {
            string name = null;
            int length = 0;
            if (secrets.TryGetValue(text[i], out var some))
                foreach (var s in some)
                {
                    int left = text.Length - i;
                    if (left < s.value.Length)
                    {
                        if (last || string.CompareOrdinal(text, i, s.value, 0, left) != 0)
                            continue;
                        rest = text.Substring(i);
                        return done.ToString();
                    }
                    if (string.CompareOrdinal(text, i, s.value, 0, s.value.Length) != 0)
                        continue;
                    (name, length) = (s.name, s.value.Length);
                    break;
                }
            if (name == null)
                done.Append(text[i++]);
            else
            {
                done.Append(name);
                i += length;
            }
        }
        return done.ToString();
    }
}
