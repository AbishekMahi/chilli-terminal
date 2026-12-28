using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

// Takes the values of saved keys out of text before an agent reads it: the answer of a service, and what a command prints
// (also in pieces). It stops a key that is printed by accident. A program that changes the value first can still print it.
sealed class VaultMask
{
    const int Shortest = 6; // shorter values stand in normal text too

    readonly List<(string value, string name)> secrets;
    string held = "";

    public VaultMask(IEnumerable<KeyValuePair<string, string>> keys)
    {
        var all = new List<(string, string)>();
        foreach (var k in keys)
        {
            string shown = "[" + k.Key + "]";
            foreach (string part in new[] { k.Value }.Concat(k.Value.Split('\n').Select(l => l.Trim('\r'))))
                if (part.Length >= Shortest)
                {
                    all.Add((part, shown));
                    all.Add((Uri.EscapeDataString(part), shown));
                    all.Add((Convert.ToBase64String(Encoding.UTF8.GetBytes(part)), shown));
                }
        }
        // the longest first: a key can be the start of another one
        secrets = all.Distinct().OrderByDescending(s => s.Item1.Length).ToList();
    }

    public string Clean(string text)
    {
        foreach (var (value, name) in secrets)
            text = text.Replace(value, name, StringComparison.Ordinal);
        return text;
    }

    // One piece of a stream. An end that could be the start of a key waits for the next piece
    public string Next(string piece)
    {
        string text = Clean(held + piece);
        int keep = 0;
        foreach (var (value, _) in secrets)
            for (int n = Math.Min(value.Length - 1, text.Length); n > keep; n--)
                if (text.EndsWith(value.Substring(0, n), StringComparison.Ordinal))
                {
                    keep = n;
                    break;
                }
        held = text.Substring(text.Length - keep);
        return text.Substring(0, text.Length - keep);
    }

    public string End()
    {
        string rest = held;
        held = "";
        return rest;
    }
}
