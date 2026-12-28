using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

// The GGUF files Chilli knows, kept in one json file. Only files Chilli downloaded itself are ever deleted. No window code.

sealed class ModelEntry
{
    public string Id { get; set; }
    public string Label { get; set; }
    public string Path { get; set; }
    public long Size { get; set; }
    public string Repo { get; set; }
    public string File { get; set; }
    public string Sha256 { get; set; }
    public bool Owned { get; set; }
    public bool Hidden { get; set; } // taken off the list by the user, though the file is still there
    public long Modified { get; set; } // milliseconds since 1970, of the file when it was added

    public ModelEntry Copy()
    {
        return (ModelEntry)MemberwiseClone();
    }
}

sealed class ModelLibrary
{
    public const int MaxEntries = 200;
    const int MaxLabel = 120,
        MaxName = 300,
        MaxLinks = 8,
        MaxNamePart = 80,
        IdBytes = 8;

    static readonly JsonSerializerOptions Json = new JsonSerializerOptions
    {
        WriteIndented = true,
        // letters of other languages stay short, so the file stays below the reading limit
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    readonly string store;
    readonly object gate = new object();
    readonly List<ModelEntry> entries = new List<ModelEntry>();

    public string Folder { get; }

    public ModelLibrary(string jsonPath, string downloadFolder)
    {
        store = jsonPath;
        Folder = Os.NoEnd(System.IO.Path.GetFullPath(downloadFolder));
    }

    public List<ModelEntry> Entries
    {
        get
        {
            lock (gate)
                return entries.Where(e => !e.Hidden).Select(e => e.Copy()).ToList();
        }
    }

    public ModelEntry Find(string id)
    {
        lock (gate)
            return entries.FirstOrDefault(e => e.Id == id && !e.Hidden)?.Copy();
    }

    public void Load()
    {
        lock (gate)
        {
            entries.Clear();
            string text = SafeFile.ReadValid(store, SafeFile.IsJsonArray);
            if (text == null)
                return;
            using var document = JsonDocument.Parse(text);
            foreach (var item in document.RootElement.EnumerateArray())
            {
                if (entries.Count >= MaxEntries)
                    break;
                var entry = Read(item);
                if (entry != null && !entries.Any(e => e.Id == entry.Id || e.Path.Equals(entry.Path, Os.Names)))
                    entries.Add(entry);
            }
        }
    }

    // One entry of a file anybody could have written; null when it cannot be used.
    static ModelEntry Read(JsonElement item)
    {
        ModelEntry entry;
        try
        {
            entry = item.ValueKind == JsonValueKind.Object ? item.Deserialize<ModelEntry>() : null;
        }
        catch (Exception e) when (e is JsonException || e is InvalidOperationException)
        {
            return null;
        }
        if (entry?.Id == null || entry.Id.Length != IdBytes * 2 || !ModelDownload.IsHex(entry.Id) || !IsGgufPath(entry.Path))
            return null;
        entry.Label = TextClean.Clean(entry.Label, MaxLabel);
        if (entry.Label.Length == 0)
            entry.Label = LabelOf(entry.Path);
        entry.Repo = TextClean.Clean(entry.Repo, MaxName);
        entry.File = TextClean.Clean(entry.File, MaxName);
        entry.Sha256 = ModelDownload.IsSha256(entry.Sha256) ? entry.Sha256 : "";
        entry.Size = Math.Max(0, entry.Size);
        return entry;
    }

    public void Save()
    {
        lock (gate)
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(store));
            SafeFile.WriteAtomic(store, JsonSerializer.Serialize(entries, Json));
        }
    }

    static bool IsGgufPath(string path)
    {
        return SafePath.IsPlainFilePath(path) && path.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase);
    }

    static string LabelOf(string path)
    {
        return TextClean.Clean(System.IO.Path.GetFileNameWithoutExtension(path), MaxLabel);
    }

    // The file behind a usable path, or null: missing, not a plain local file, or a link that leads to something else.
    // Links are followed by hand, so that one to another computer is refused before anything touches it.
    public static FileInfo Usable(string path)
    {
        try
        {
            for (int links = 0; links <= MaxLinks && IsGgufOrBlob(path, links); links++)
            {
                var info = new FileInfo(path);
                if (info.LinkTarget == null)
                    return info.Exists ? info : null;
                path = System.IO.Path.GetFullPath(info.LinkTarget, info.DirectoryName);
            }
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { } // refused
        return null;
    }

    // download caches keep the data in files without an ending and link to them
    static bool IsGgufOrBlob(string path, int links)
    {
        return links == 0 ? IsGgufPath(path) : SafePath.IsPlainFilePath(path);
    }

    static bool IsGguf(FileInfo file)
    {
        try
        {
            using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read);
            var magic = new byte[4];
            return stream.ReadAtLeast(magic, magic.Length, false) == magic.Length && magic.AsSpan().SequenceEqual("GGUF"u8);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            return false;
        }
    }

    // A file of the user's own: it stays where it is. problem: "path", "notGguf" or "limit".
    public ModelEntry Add(string path, out string problem)
    {
        return Put(path, null, null, null, false, out problem);
    }

    // Files that lie on this computer anyway. One the user removed from the list stays away. true = the list is another now
    public bool AddFound(IEnumerable<string> paths)
    {
        bool changed = false;
        // by the real file too: a cache can offer the same one through another link later
        var known = new HashSet<string>(Os.Mac ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
        lock (gate)
            foreach (var e in entries)
            {
                known.Add(e.Path);
                if (Usable(e.Path) is FileInfo file)
                    known.Add(file.FullName);
            }
        foreach (string path in paths)
            if (!known.Contains(path) && Usable(path) is FileInfo real && known.Add(real.FullName))
                changed |= Add(path, out _) != null;
        return changed;
    }

    // A file Chilli has just downloaded into Folder.
    public ModelEntry AddDownloaded(string path, string repo, string file, string sha256, out string problem)
    {
        problem = "path";
        if (!IsOwnable(path))
            return null;
        return Put(path, repo, file, sha256, true, out problem);
    }

    ModelEntry Put(string path, string repo, string file, string sha256, bool owned, out string problem)
    {
        var found = Usable(path);
        problem = "path";
        if (found == null)
            return null;
        problem = "notGguf";
        if (!IsGguf(found))
            return null;
        lock (gate)
        {
            problem = null;
            var old = entries.FirstOrDefault(e => e.Path.Equals(path, Os.Names));
            if (old != null && !owned)
            {
                old.Hidden = false;
                return old.Copy();
            }
            problem = "limit";
            if (old == null && entries.Count >= MaxEntries)
                return null;
            var entry = new ModelEntry
            {
                Id = old?.Id ?? Convert.ToHexString(RandomNumberGenerator.GetBytes(IdBytes)).ToLowerInvariant(),
                Label = LabelOf(path),
                Path = path,
                Size = found.Length,
                Repo = TextClean.Clean(repo, MaxName),
                File = TextClean.Clean(file, MaxName),
                Sha256 = ModelDownload.IsSha256(sha256) ? sha256.ToLowerInvariant() : "",
                Owned = owned,
                Modified = new DateTimeOffset(found.LastWriteTimeUtc).ToUnixTimeMilliseconds(),
            };
            var next = entries.Where(e => e != old).Append(entry).ToList();
            // a list that could not be read back is not made
            if (Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(next, Json)) > SafeFile.MaxRead)
                return null;
            entries.Clear();
            entries.AddRange(next);
            problem = null;
            return entry.Copy();
        }
    }

    // Where a download goes: one plain name in Folder, different for different content.
    public string TargetFor(string repo, string file, string sha256)
    {
        if (!ModelDownload.IsSha256(sha256))
            throw new ArgumentException("sha256");
        string owner = Plain((repo ?? "").Replace("/", "--")),
            name = file ?? "";
        name = name.Substring(name.LastIndexOf('/') + 1);
        if (name.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase))
            name = name.Substring(0, name.Length - 5);
        return System.IO.Path.Combine(
            Folder,
            "m-" + owner + "--" + Plain(name) + "-" + sha256.Substring(0, 8).ToLowerInvariant() + ".gguf"
        );
    }

    static string Plain(string text)
    {
        var plain = text.Take(MaxNamePart).Select(c => char.IsAsciiLetterOrDigit(c) || c == '-' || c == '_' || c == '.' ? c : '_');
        return new string(plain.ToArray());
    }

    // Inside Folder, and neither the file nor a folder on the way to it is a link.
    bool IsOwnable(string path)
    {
        if (!IsGgufPath(path))
            return false;
        try
        {
            string full = System.IO.Path.GetFullPath(path);
            if (!full.StartsWith(Folder + Os.Sep, Os.Names) || new FileInfo(full).LinkTarget != null)
                return false;
            for (string dir = System.IO.Path.GetDirectoryName(full); dir != null; dir = System.IO.Path.GetDirectoryName(dir))
            {
                if (new DirectoryInfo(dir).LinkTarget != null)
                    return false;
                if (dir.Equals(Folder, Os.Names))
                    return true;
            }
            return false;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException)
        {
            return false;
        }
    }

    // false = nothing changed: no such entry, or its file could not be deleted (it is in use). The caller saves.
    public bool Remove(string id, bool deleteFile)
    {
        lock (gate)
        {
            var entry = entries.FirstOrDefault(e => e.Id == id && !e.Hidden);
            if (entry == null)
                return false;
            if (!entry.Owned && Usable(entry.Path) != null)
            {
                entry.Hidden = true; // else the next look would bring it back
                return true;
            }
            // the json file is not trusted: the place of the file decides, not only the mark
            if (deleteFile && entry.Owned && IsOwnable(entry.Path))
                try
                {
                    System.IO.File.Delete(System.IO.Path.GetFullPath(entry.Path));
                }
                catch (DirectoryNotFoundException) { } // already gone
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    return false;
                }
            entries.Remove(entry);
            return true;
        }
    }
}
