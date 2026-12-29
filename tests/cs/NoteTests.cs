using System;
using System.IO;
using System.Linq;

// The quick notes: app/NoteStore.cs. What matters most: no text is ever lost
static class NoteTests
{
    const string A = "11111111-2222-4333-8444-555555555555",
        B = "21111111-2222-4333-8444-555555555555";

    public static void Run(Action<string, Func<bool>> T)
    {
        string dir = Path.Combine(Path.GetTempPath(), "chilli-notes-" + Guid.NewGuid().ToString("N"));
        string file = Path.Combine(dir, A + ".json");
        NoteStore Fresh()
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, true);
            return new NoteStore(dir);
        }
        Note Only(NoteStore s) => s.List(out _).Single();
        bool Throws(Action a)
        {
            try
            {
                a();
                return false;
            }
            catch (ArgumentException)
            {
                return true;
            }
        }
        try
        {
            T(
                "notes: several are saved and read by the next start, newest first",
                () =>
                {
                    var s = Fresh();
                    s.Save(A, "first\nline 漢 \U0001F336", "", false, 1);
                    s.Save(B, "second", "blue", false, 2);
                    var l = new NoteStore(dir).List(out int hidden);
                    return hidden == 0 && l.Count == 2 && l[0].Text == "second" && l[0].Color == "blue" && l[1].Text == "first\nline 漢 \U0001F336";
                }
            );
            T(
                "notes: an empty new note makes no file",
                () =>
                {
                    var s = Fresh();
                    s.Save(A, "", "", false, 1);
                    return !File.Exists(file) && s.List(out _).Count == 0;
                }
            );
            T(
                "notes: archived and put back, the text stays",
                () =>
                {
                    var s = Fresh();
                    s.Save(A, "keep me", "", false, 1);
                    s.Save(A, "keep me", "", true, 2);
                    bool away = Only(s).Archived;
                    s.Save(A, "keep me", "", false, 3);
                    return away && !Only(s).Archived && Only(s).Text == "keep me" && Only(s).Made == 1;
                }
            );
            T(
                "notes: text that is emptied at once is an earlier version",
                () =>
                {
                    var s = Fresh();
                    string text = "a long text that took some time to write";
                    s.Save(A, text, "", false, 1);
                    s.Save(A, "", "", false, 2);
                    return Only(s).Text == "" && new NoteStore(dir).Versions(A).Single().Text == text;
                }
            );
            T(
                "notes: text that is removed letter by letter is kept too",
                () =>
                {
                    var s = Fresh();
                    string text = new string('x', 60) + "end";
                    s.Save(A, "x", "", false, 1);
                    s.Save(A, text, "", false, 2);
                    for (int n = text.Length - 1; n >= 0; n--)
                        s.Save(A, text.Substring(0, n), "", false, 3);
                    return s.Versions(A).Single().Text == text;
                }
            );
            T(
                "notes: what was written after a small correction is kept too",
                () =>
                {
                    var s = Fresh();
                    string text = "a text that was written after the correction";
                    s.Save(A, "a texd", "", false, 1);
                    s.Save(A, "a tex", "", false, 1000000);
                    s.Save(A, "a text", "", false, 1000001);
                    s.Save(A, "a tex", "", false, 1000002);
                    s.Save(A, text, "", false, 1000003);
                    s.Save(A, "", "", false, 1000004);
                    return s.Versions(A)[0].Text == text;
                }
            );
            T(
                "notes: a short number that is replaced is kept, also digit by digit",
                () =>
                {
                    var s = Fresh();
                    s.Save(A, "x call 5551", "", false, 1);
                    s.Save(A, "call 5551", "", false, 1000000); // takes the first version, five minutes are over
                    s.Save(A, "call 9999", "", false, 1000001);
                    bool atOnce = s.Versions(A)[0].Text == "call 5551";
                    foreach (string t in new[] { "call 1999", "call 1299", "call 1239", "call 1234" })
                        s.Save(A, t, "", false, 1000002);
                    return atOnce && s.Versions(A).Any(v => v.Text == "call 9999");
                }
            );
            T(
                "notes: a broken file is copied aside also when its copy is good",
                () =>
                {
                    var s = Fresh();
                    s.Save(A, "one", "", false, 1);
                    s.Save(A, "one two", "", false, 2);
                    File.WriteAllText(file, "{ newer words");
                    s.Save(A, "one three", "", false, 5);
                    s.Save(A, "one three four", "", false, 6);
                    return Directory.GetFiles(dir, "*.unreadable-5").Any(f => File.ReadAllText(f) == "{ newer words");
                }
            );
            T(
                "notes: writing on makes no versions",
                () =>
                {
                    var s = Fresh();
                    for (int n = 1; n < 100; n++)
                        s.Save(A, new string('a', n), "", false, n * 600000L);
                    return s.Versions(A).Count == 0;
                }
            );
            T(
                "notes: a broken or missing file comes back from its copy",
                () =>
                {
                    var s = Fresh();
                    s.Save(A, "one", "", false, 1);
                    s.Save(A, "one two", "", false, 2);
                    File.WriteAllText(file, "{ broken");
                    bool broken = Only(s).Text == "one";
                    File.Delete(file);
                    return broken && Only(s).Text == "one";
                }
            );
            T(
                "notes: a file nobody can read is counted, and copied before it is written over",
                () =>
                {
                    var s = Fresh();
                    Directory.CreateDirectory(dir);
                    File.WriteAllText(file, "{ broken words");
                    bool none = s.List(out int hidden).Count == 0 && hidden == 1;
                    s.Save(A, "new", "", false, 5);
                    return none && Directory.GetFiles(dir, "*.unreadable-5").Any(f => File.ReadAllText(f) == "{ broken words");
                }
            );
            T(
                "notes: a line that was cut off does not hide the other versions",
                () =>
                {
                    var s = Fresh();
                    s.Save(A, new string('a', 50), "", false, 1);
                    s.Save(A, new string('b', 50), "", false, 2);
                    File.AppendAllText(Path.Combine(dir, A + ".old.jsonl"), "{\"at\":3,\"te");
                    s.Save(A, new string('c', 50), "", false, 3);
                    return s.Versions(A).Select(v => v.Text[0]).SequenceEqual("ba");
                }
            );
            T(
                "notes: refused: other ids, a foreign color, too much text",
                () =>
                {
                    var s = Fresh();
                    return Throws(() => s.Save("../x", "a", "", false, 1))
                        && Throws(() => s.Save(A, "a", "url(x)", false, 1))
                        && Throws(() => s.Save(A, new string('a', NoteStore.MaxText + 1), "", false, 1))
                        && !Directory.Exists(dir);
                }
            );
            T(
                "notes: an agent can add one, and the log does not hold its words",
                () =>
                {
                    string Why(string json, out string log)
                    {
                        using var d = System.Text.Json.JsonDocument.Parse(json);
                        return UiAgentCore.Validate("note", d.RootElement, out _, out _, out log);
                    }
                    string big = new string('a', NoteStore.MaxAdded + 1);
                    return UiAgentCore.Known("note")
                        && Why("{\"text\":\"buy milk\",\"color\":\"pink\"}", out string log) == null
                        && !log.Contains("milk")
                        && Why("{\"text\":\" \"}", out _) != null
                        && Why("{}", out _) != null
                        && Why("{\"text\":\"a\",\"color\":\"red\"}", out _) != null
                        && Why("{\"text\":\"" + big + "\"}", out _) != null;
                }
            );
            T(
                "background: an agent can name a picture on this computer, the log holds no path",
                () =>
                {
                    string Why(string path, out string log)
                    {
                        using var d = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(new { path }));
                        return UiAgentCore.Validate("background", d.RootElement, out _, out _, out log);
                    }
                    string good = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "forest.png");
                    return UiAgentCore.Known("background")
                        && Why(good, out string log) == null
                        && !log.Contains("forest")
                        && Why("forest.png", out _) != null
                        && Why("https://example.com/a.png", out _) != null
                        && Why("\\\\server\\share\\a.png", out _) != null
                        && Why(null, out _) != null;
                }
            );
            T(
                "notes: the group and the pin are kept, a strange group is refused",
                () =>
                {
                    var s = Fresh();
                    s.Save(A, "a", "", false, 1, "Work", true);
                    var n = Only(new NoteStore(dir));
                    return n.Group == "Work"
                        && n.Pinned
                        && Throws(() => s.Save(A, "a", "", false, 2, "a\nb"))
                        && Throws(() => s.Save(A, "a", "", false, 2, new string('g', 41)));
                }
            );
            T(
                "notes: only a deleted note can be erased, then all its files are gone and the others stay",
                () =>
                {
                    const string B = "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb";
                    var s = Fresh();
                    s.Save(A, "a long first text", "", false, 1);
                    s.Save(A, "", "", false, 2);
                    s.Save(B, "other", "", false, 3);
                    bool refused = Throws(() => s.Erase(A));
                    s.Save(A, "", "", true, 4);
                    bool had = Directory.GetFiles(dir, A + ".*").Length > 1;
                    s.Erase(A);
                    s.Erase(A);
                    return refused && had && Directory.GetFiles(dir, A + ".*").Length == 0 && Only(new NoteStore(dir)).Id == B;
                }
            );
            T(
                "notes: a damaged file is not erased because its copy says deleted",
                () =>
                {
                    var s = Fresh();
                    s.Save(A, "text", "", true, 1);
                    s.Save(A, "text", "", false, 2);
                    string file = Path.Combine(dir, A + ".json");
                    File.WriteAllText(file, "broken");
                    return Throws(() => s.Erase(A)) && File.ReadAllText(file) == "broken";
                }
            );
            T(
                "notes: the longest text can be read back, whatever is in it",
                () =>
                {
                    var s = Fresh();
                    string text = new string('\u0001', NoteStore.MaxText);
                    s.Save(A, text, "", false, 1);
                    return Only(s).Text == text;
                }
            );
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, true);
        }
    }
}
