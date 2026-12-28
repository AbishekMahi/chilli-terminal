using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

// The list of models on this computer: what may be added, and above all what is never deleted.
static class ModelLibraryTests
{
    sealed class Box : IDisposable
    {
        public readonly string Dir = Directory.CreateTempSubdirectory("chilli-library-").FullName;
        public string Store => Path.Combine(Dir, "models.json");
        public string Folder => Path.Combine(Dir, "models");

        public Box()
        {
            Directory.CreateDirectory(Folder);
        }

        public ModelLibrary Library()
        {
            return new ModelLibrary(Store, Folder);
        }

        public string Gguf(string name, string start = "GGUF")
        {
            string path = Path.Combine(Dir, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, start + "data");
            return path;
        }

        public void Dispose()
        {
            Directory.Delete(Dir, true);
        }
    }

    // false = Windows without the right to make links
    static bool Link(string link, string target, bool folder = false)
    {
        try
        {
            if (folder)
                Directory.CreateSymbolicLink(link, target);
            else
                File.CreateSymbolicLink(link, target);
            return true;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            return false;
        }
    }

    static string Problem(ModelLibrary library, string path)
    {
        return library.Add(path, out var problem) == null ? problem : "ok";
    }

    static string Json(params (string Id, string Path, bool Owned)[] entries)
    {
        return JsonSerializer.Serialize(
            entries.Select(e => new
            {
                e.Id,
                e.Path,
                e.Owned,
            })
        );
    }

    const string Id = "0123456789abcdef";

    // a list that says Chilli owns this file, then "delete it": the file must survive
    static bool Survives(Box box, string listed, string file)
    {
        File.WriteAllText(box.Store, Json((Id, listed, true)));
        var library = box.Library();
        library.Load();
        library.Remove(Id, true);
        return File.Exists(file);
    }

    public static void Run(Action<string, Func<bool>> T)
    {
        T(
            "model library: a file is added where it is, saved and read back",
            () =>
            {
                using var box = new Box();
                string path = box.Gguf("Modèle-Q4.gguf");
                var library = box.Library();
                var added = library.Add(path, out var problem);
                library.Save();
                var again = box.Library();
                again.Load();
                var read = again.Entries.Single();
                return problem == null
                    && added.Id.Length == 16
                    && read.Id == added.Id
                    && read.Path == path
                    && read.Label == "Modèle-Q4"
                    && read.Size == 8
                    && !read.Owned
                    && read.Modified > 0
                    && library.Add(path, out _).Id == added.Id
                    && library.Entries.Count == 1;
            }
        );
        T(
            "model library: only an existing plain local GGUF file is added",
            () =>
            {
                using var box = new Box();
                var library = box.Library();
                Directory.CreateDirectory(Path.Combine(box.Dir, "folder.gguf"));
                return Problem(library, Path.Combine(box.Dir, "missing.gguf")) == "path"
                    && Problem(library, box.Gguf("model.bin")) == "path"
                    && Problem(library, Path.Combine(box.Dir, "folder.gguf")) == "path"
                    && Problem(library, "model.gguf") == "path"
                    && Problem(library, "\\\\server\\share\\m.gguf") == "path"
                    && Problem(library, null) == "path"
                    && Problem(library, box.Gguf("other.gguf", "PK..")) == "notGguf"
                    && Problem(library, box.Gguf("short.gguf", "")) == "notGguf"
                    && library.Entries.Count == 0;
            }
        );
        T(
            "model library: a link to a model in a cache is taken, one that leads nowhere good is not",
            () =>
            {
                using var box = new Box();
                string blob = box.Gguf("blob"),
                    good = Path.Combine(box.Dir, "good.gguf"),
                    loop = Path.Combine(box.Dir, "loop.gguf"),
                    far = Path.Combine(box.Dir, "far.gguf");
                if (!Link(good, "blob") || !Link(loop, loop))
                    return true;
                Link(far, OperatingSystem.IsWindows() ? "\\\\server\\share\\m" : "/net/server/m");
                var library = box.Library();
                return Problem(library, good) == "ok" && Problem(library, loop) == "path" && Problem(library, far) == "path";
            }
        );
        T(
            "model library: at most 200 entries",
            () =>
            {
                using var box = new Box();
                var library = box.Library();
                for (int i = 0; i < ModelLibrary.MaxEntries; i++)
                    if (Problem(library, box.Gguf("m" + i + ".gguf")) != "ok")
                        return false;
                return Problem(library, box.Gguf("one-more.gguf")) == "limit" && library.Entries.Count == ModelLibrary.MaxEntries;
            }
        );
        T(
            "model library: a damaged or hostile list gives no entries and no exception",
            () =>
            {
                using var box = new Box();
                return new[]
                {
                    "",
                    "{",
                    "{}",
                    "null",
                    "[null,1,\"a\",[],{}]",
                    "[{\"Id\":5}]",
                    "[{\"Id\":\"" + Id + "\",\"Path\":7}]",
                    "[{\"Id\":\"" + Id + "\",\"Path\":\"/a.gguf\",\"Size\":\"x\"}]",
                    new string('[', 100000),
                    "[" + new string(' ', 2 << 20) + "]",
                }.All(text =>
                {
                    File.WriteAllText(box.Store, text);
                    var library = box.Library();
                    library.Load();
                    return library.Entries.Count == 0;
                });
            }
        );
        T(
            "model library: bad entries are left out, the good ones stay",
            () =>
            {
                using var box = new Box();
                string good = box.Gguf("good.gguf");
                File.WriteAllText(
                    box.Store,
                    Json(
                        ("../../x", box.Gguf("a.gguf"), false),
                        (Id, "relative.gguf", false),
                        (Id, box.Gguf("b.txt"), false),
                        (Id, good, false),
                        (Id, box.Gguf("same-id.gguf"), false),
                        ("fedcba9876543210", good, false)
                    )
                );
                var library = box.Library();
                library.Load();
                return library.Entries.Single().Path == good && library.Entries[0].Label == "good";
            }
        );
        T(
            "model library: a file of the user is never deleted",
            () =>
            {
                using var box = new Box();
                string path = box.Gguf("models/mine.gguf");
                var library = box.Library();
                var entry = library.Add(path, out _);
                return library.Remove(entry.Id, true) && File.Exists(path) && library.Entries.Count == 0;
            }
        );
        T(
            "model library: a downloaded file is deleted when asked, else kept",
            () =>
            {
                using var box = new Box();
                var library = box.Library();
                string keep = box.Gguf("models/keep.gguf"),
                    gone = box.Gguf("models/gone.gguf");
                var a = library.AddDownloaded(keep, "o/m", "keep.gguf", new string('a', 64), out _);
                var b = library.AddDownloaded(gone, "o/m", "gone.gguf", new string('a', 64), out _);
                return a.Owned
                    && library.Remove(a.Id, false)
                    && library.Remove(b.Id, true)
                    && File.Exists(keep)
                    && !File.Exists(gone)
                    && !library.Remove(b.Id, true);
            }
        );
        T(
            "model library: a list that claims a file outside the folder cannot delete it",
            () =>
            {
                using var box = new Box();
                string outside = box.Gguf("outside.gguf"),
                    sibling = box.Gguf("models-other/s.gguf"),
                    up = Path.Combine(box.Folder, "..", "outside.gguf");
                return Survives(box, outside, outside) && Survives(box, sibling, sibling) && Survives(box, up, outside);
            }
        );
        T(
            "model library: nothing is deleted through a link",
            () =>
            {
                using var box = new Box();
                string outside = box.Gguf("elsewhere/o.gguf"),
                    link = Path.Combine(box.Folder, "link.gguf"),
                    folder = Path.Combine(box.Folder, "sub");
                if (!Link(link, outside) || !Link(folder, Path.GetDirectoryName(outside), true))
                    return true;
                var library = box.Library();
                return Survives(box, link, outside)
                    && File.Exists(link)
                    && Survives(box, Path.Combine(folder, "o.gguf"), outside)
                    && library.AddDownloaded(link, "o/m", "o.gguf", null, out var problem) == null
                    && problem == "path";
            }
        );
        T(
            "model library: a download goes to one plain name in the folder",
            () =>
            {
                using var box = new Box();
                var library = box.Library();
                string sum = new string('a', 64),
                    target = library.TargetFor("../..", "../../etc/pa:ss\u202E.gguf", sum),
                    device = library.TargetFor("con/nul", "CON.gguf", sum);
                return Path.GetDirectoryName(target) == library.Folder
                    && Path.GetDirectoryName(device) == library.Folder
                    && SafePath.IsPlainFilePath(target)
                    && SafePath.IsPlainFilePath(device)
                    && target != library.TargetFor("../..", "../../etc/pa:ss\u202E.gguf", new string('b', 64));
            }
        );
    }
}
