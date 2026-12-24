using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

// chilli-cli guide: the manual for an agent (and for people). Only fixed text that ships with Chilli: no window, no session and
// no setting is read, so it also works while agent access is off. The text is written by scripts/gen-features.js from the in-app help.
static class Guide
{
    public sealed class Part
    {
        public string Id,
            Name,
            Group,
            Body;
    }

    public static string Load()
    {
        using (var s = typeof(Guide).Assembly.GetManifestResourceStream("guide.txt"))
        {
            if (s == null)
                return "";
            using (var r = new StreamReader(s))
                return r.ReadToEnd().Replace("\r\n", "\n");
        }
    }

    public static List<Part> Parse(string text)
    {
        var parts = new List<Part>();
        foreach (string block in ("\n" + text).Split(new[] { "\n=== " }, StringSplitOptions.RemoveEmptyEntries))
        {
            int end = block.IndexOf('\n');
            if (end < 0)
                continue;
            var head = block.Substring(0, end).Split('|');
            if (head.Length != 3)
                continue;
            parts.Add(
                new Part
                {
                    Id = head[0].Trim(),
                    Name = head[1].Trim(),
                    Group = head[2].Trim(),
                    Body = block.Substring(end + 1).Trim(),
                }
            );
        }
        return parts;
    }

    const int MaxWords = 12,
        ShownInFull = 4,
        ShownByName = 20;
    const double InName = 50, // points
        InTitle = 10,
        InText = 1;

    // they say nothing about what is looked for
    static readonly HashSet<string> Small = new HashSet<string>
    {
        "a",
        "an",
        "the",
        "how",
        "do",
        "does",
        "i",
        "to",
        "in",
        "on",
        "of",
        "is",
        "can",
        "my",
        "with",
        "for",
        "and",
        "what",
        "use",
        "chilli",
    };

    // without the s of the plural
    static string Stem(string w)
    {
        return w.Length > 3 && w.EndsWith('s') && !w.EndsWith("ss", StringComparison.Ordinal) ? w.Substring(0, w.Length - 1) : w;
    }

    // best first: the parts with a word in their title, and those with the most words in their text
    public static List<Part> Find(List<Part> all, string query)
    {
        string q = (query ?? "").Trim().ToLowerInvariant();
        var one = all.Find(p => p.Id == q || p.Name.ToLowerInvariant() == q);
        if (one != null)
            return new List<Part> { one };
        var words = q.Split(new[] { ' ', '-', '/', ',', '?', '.', '"' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(w => !Small.Contains(w))
            .Select(Stem)
            .Distinct()
            .Take(MaxWords)
            .ToList();
        if (words.Count == 0)
            return new List<Part>();
        // a rare word says more than one that is everywhere ("theme" against "change")
        var rare = words.ToDictionary(
            w => w,
            w =>
            {
                int n = all.Count(p => (p.Id + " " + p.Name + " " + p.Body).IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0);
                return 1 + Math.Log((all.Count + 1.0) / (n + 1));
            }
        );
        var r = new List<(Part p, int hit, double score)>();
        foreach (var p in all)
        {
            string head = (p.Id + " " + p.Name).ToLowerInvariant(),
                body = p.Body.ToLowerInvariant();
            int hit = 0;
            double score = q.Length > 3 && p.Name.ToLowerInvariant().Contains(q) ? InName : 0;
            foreach (var w in words)
            {
                bool h = head.Contains(w),
                    b = body.Contains(w);
                if (h || b)
                    hit++;
                score +=
                    (
                        h ? InTitle
                        : b ? InText
                        : 0
                    ) * rare[w];
            }
            if (hit > 0)
                r.Add((p, hit, score));
        }
        if (r.Count == 0)
            return new List<Part>();
        int most = r.Max(x => x.hit);
        return r.Where(x => x.hit == most || x.score >= InTitle).OrderByDescending(x => x.score).Select(x => x.p).ToList();
    }

    static string Full(Part p)
    {
        return "## " + p.Name + "  (" + p.Id + ")\n" + p.Body + "\n";
    }

    public static string Answer(string text, string query)
    {
        var all = Parse(text);
        if (all.Count == 0)
            return null;
        if (string.IsNullOrWhiteSpace(query))
            return all[0].Body
                + "\n\nTopics (chilli-cli guide TOPIC shows one in full; any words work too, like: chilli-cli guide split pane):\n"
                + string.Join(
                    "\n",
                    all.Skip(1).GroupBy(p => p.Group).Select(g => "- " + g.Key + ": " + string.Join(", ", g.Select(p => p.Id)))
                )
                + "\n";
        var f = Find(all, query);
        if (f.Count == 0)
            return "Nothing about that. chilli-cli guide lists every topic.\n";
        return string.Join("\n", f.Take(ShownInFull).Select(Full))
            + (f.Count > ShownInFull ? "\nAlso: " + string.Join(", ", f.Skip(ShownInFull).Take(ShownByName).Select(p => p.Id)) + "\n" : "");
    }
}
