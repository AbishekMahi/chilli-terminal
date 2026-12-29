using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

sealed class Note
{
    public string Id { get; set; } = "";
    public string Text { get; set; } = "";
    public string Color { get; set; } = "";
    public long Made { get; set; }
    public long Changed { get; set; }
    public bool Archived { get; set; }
    public string Group { get; set; } = "";
    public bool Pinned { get; set; }
}

sealed class NoteVersion
{
    public long At { get; set; }
    public string Text { get; set; } = "";
}

// The quick notes, one file each. No window code. A deleted note is only marked ("archived") and can be
// brought back; text that is changed or removed goes to a second file beside it first. Only Erase removes files.
sealed class NoteStore
{
    public const int MaxText = 100000,
        MaxAdded = 20000, // by an agent
        MaxListed = 2000,
        MaxVersions = 100;
    public const int MaxGroup = 40;
    const int Typo = 3; // characters
    const long KeepEveryMs = 5 * 60 * 1000,
        MaxOldBytes = 4 * 1024 * 1024;
    static readonly string[] Colors = { "", "pink", "green", "blue", "plain" }; // "" = yellow

    readonly string dir;
    readonly object gate = new object();
    readonly Dictionary<string, Kept> kept = new Dictionary<string, Kept>(); // the notes changed since the start

    sealed class Kept
    {
        public long At; // the last version
        public int Small; // characters that were removed since then
        public string First, // the text before the first of them
            Run; // the text before the deletion that goes on now, null = none
        public bool RunKept;
    }

    public NoteStore(string folder)
    {
        dir = folder;
    }

    public static bool Ok(string id, string text, string color)
    {
        return ChatCore.IdOk(id) && text != null && text.Length <= MaxText && ColorOk(color);
    }

    public static bool GroupOk(string group)
    {
        return group != null && group.Length <= MaxGroup && group.Trim() == group && !group.Any(char.IsControl);
    }

    public static bool ColorOk(string color)
    {
        return Colors.Contains(color);
    }

    string FileOf(string id)
    {
        if (!ChatCore.IdOk(id))
            throw new ArgumentException("not the id of a note");
        return Path.Combine(dir, id + ".json");
    }

    string OldFileOf(string id)
    {
        return Path.ChangeExtension(FileOf(id), ".old.jsonl");
    }

    static Note Parse(string json, string id)
    {
        try
        {
            var n = json == null ? null : JsonSerializer.Deserialize<Note>(json, ChatCore.Json);
            return n != null && n.Id == id && Ok(id, n.Text, n.Color) && GroupOk(n.Group) ? n : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    Note Load(string id)
    {
        return Parse(SafeFile.ReadValid(FileOf(id), t => Parse(t, id) != null), id);
    }

    // the pinned ones and then the newest first. hidden: notes that are not in the list, because there are too many or the file cannot be read
    public List<Note> List(out int hidden)
    {
        hidden = 0;
        var found = new List<Note>();
        lock (gate)
        {
            if (!Directory.Exists(dir))
                return found;
            // a note whose file is gone comes back from its copy
            var ids = Directory
                .EnumerateFiles(dir)
                .Select(Path.GetFileName)
                .Where(f => f.EndsWith(".json") || f.EndsWith(".json.bak"))
                .Select(f => f.Substring(0, f.IndexOf('.')))
                .Where(ChatCore.IdOk)
                .Distinct();
            foreach (string id in ids)
                if (Load(id) is Note n)
                    found.Add(n);
                else
                    hidden++;
        }
        hidden += Math.Max(0, found.Count - MaxListed);
        return found.OrderByDescending(n => n.Pinned).ThenByDescending(n => n.Made).Take(MaxListed).ToList();
    }

    // Throws when the disk refuses; the page keeps the text and tries again then
    public void Save(string id, string text, string color, bool archived, long now, string group = "", bool pinned = false)
    {
        if (!Ok(id, text, color) || !GroupOk(group))
            throw new ArgumentException("not a note");
        lock (gate)
        {
            string file = FileOf(id);
            var old = Load(id);
            if (old == null && text.Length == 0)
                return;
            if (old != null && old.Text == text && old.Color == color && old.Archived == archived && old.Group == group && old.Pinned == pinned)
                return;
            Os.PrivateDir(dir);
            if (old != null)
                KeepOld(old, text, now);
            // what cannot be read is copied before it is written over: someone may still be able to repair it. A file that is only
            // locked throws here, and the page tries again
            foreach (string f in new[] { file, file + ".bak" })
                if (File.Exists(f) && Parse(SafeFile.ReadCapped(f), id) == null)
                    File.Copy(f, f + ".unreadable-" + now, true);
            var note = new Note
            {
                Id = id,
                Text = text,
                Color = color,
                Made = old?.Made ?? now,
                Changed = now,
                Archived = archived,
                Group = group,
                Pinned = pinned,
            };
            SafeFile.WriteAtomic(file, JsonSerializer.Serialize(note, ChatCore.Json));
        }
    }

    // For good, with every copy and earlier version. Only a note that was deleted before. Throws when the disk refuses
    public void Erase(string id)
    {
        lock (gate)
        {
            string file = FileOf(id);
            // the file itself must say so: its copy can be older than "bring back"
            bool there = File.Exists(file);
            var note = there ? Parse(SafeFile.ReadCapped(file), id) : Load(id);
            if (note == null && !there)
                return;
            if (note == null || !note.Archived)
                throw new ArgumentException("not a deleted note");
            // the note itself goes last: when something is locked, it is still there and can be erased again
            foreach (string f in Directory.GetFiles(dir, id + ".*").OrderBy(f => f == file))
                File.Delete(f);
            kept.Remove(id);
        }
    }

    // Before a change: the text as it was, as soon as more than a typing mistake is gone. One long deletion is one version, the
    // text before it
    void KeepOld(Note old, string text, long now)
    {
        if (!kept.TryGetValue(old.Id, out var k))
            kept[old.Id] = k = new Kept();
        int removed = Removed(old.Text, text);
        if (removed == 0)
        {
            if (text != old.Text)
                k.Run = null;
            return;
        }
        bool onlyRemoved = text.Length == old.Text.Length - removed;
        if (k.Run == null || !onlyRemoved)
            (k.Run, k.RunKept) = (old.Text, false);
        if (!k.RunKept)
        {
            k.First ??= k.Run;
            k.Small += removed;
            if (k.Small > Typo || now - k.At >= KeepEveryMs)
            {
                if (k.First != k.Run)
                    Append(old.Id, new NoteVersion { At = old.Changed, Text = k.First });
                Append(old.Id, new NoteVersion { At = old.Changed, Text = k.Run });
                (k.RunKept, k.First, k.Small, k.At) = (true, null, 0, now);
            }
        }
        if (!onlyRemoved)
            k.Run = null;
    }

    // how many characters of a are not in b, when b is a with one place changed
    static int Removed(string a, string b)
    {
        int most = Math.Min(a.Length, b.Length),
            start = 0,
            end = 0;
        while (start < most && a[start] == b[start])
            start++;
        while (end < most - start && a[a.Length - 1 - end] == b[b.Length - 1 - end])
            end++;
        return a.Length - start - end;
    }

    void Append(string id, NoteVersion v)
    {
        string file = OldFileOf(id);
        var info = new FileInfo(file);
        if (info.Exists && info.Length > MaxOldBytes)
            File.Move(file, Path.ChangeExtension(FileOf(id), ".old-" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + ".jsonl"));
        // a line that was cut off by a crash must not take this one with it
        byte[] line = new UTF8Encoding(false).GetBytes("\n" + JsonSerializer.Serialize(v, ChatCore.Json) + "\n");
        using var fs = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.Read);
        fs.Write(line, 0, line.Length);
        fs.Flush(true);
    }

    // newest first
    public List<NoteVersion> Versions(string id)
    {
        var found = new Queue<NoteVersion>();
        lock (gate)
        {
            string file = OldFileOf(id);
            if (!File.Exists(file))
                return new List<NoteVersion>();
            foreach (string line in File.ReadLines(file))
            {
                try
                {
                    if (line.Length > 0 && JsonSerializer.Deserialize<NoteVersion>(line, ChatCore.Json) is NoteVersion v && v.Text != null)
                        found.Enqueue(v);
                }
                catch (JsonException) { }
                if (found.Count > MaxVersions)
                    found.Dequeue();
            }
        }
        return found.Reverse().ToList();
    }
}
