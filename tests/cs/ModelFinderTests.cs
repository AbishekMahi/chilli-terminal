using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

// Models that are on this computer already: where they are looked for, what counts, and that one taken off the list stays off.
static class ModelFinderTests
{
    public static void Run(Action<string, Func<bool>> T)
    {
        string root = Directory.CreateTempSubdirectory("chilli-finder-").FullName;
        try
        {
            string home = Path.Combine(root, "home"),
                store = Path.Combine(root, "models.json");
            string Put(byte[] bytes, params string[] parts)
            {
                string path = Path.Combine(new[] { home }.Concat(parts).ToArray());
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, bytes);
                return path;
            }
            var good = GgufTests.File("llama");
            string own = Put(good, "models", "a folder", "one.gguf"),
                studio = Put(good, ".lmstudio", "models", "maker", "name", "two.GGUF");
            Put(good, "models", "mmproj-one.gguf");
            Put(GgufTests.File("clip"), "models", "eyes.gguf");
            Put(GgufTests.File("llama", 3), "models", "big-00001-of-00003.gguf");
            Put(new byte[] { 1, 2, 3 }, "models", "broken.gguf");
            Put(good, "models", "notes.txt");
            Put(good, "models", "a;b.gguf");
            Put(good, "elsewhere", "private.gguf");
            var places = ModelFinder.Places(home, Path.Combine(root, "r"), Path.Combine(root, "l"), _ => null);
            List<string> Found() => ModelFinder.Find(places, 0);

            T("finder: whole models of the usual places, and nothing else", () => Found().ToHashSet().SetEquals(new[] { own, studio }));
            T("finder: small files are no models", () => ModelFinder.Find(places).Count == 0);
            T(
                "finder: says where a model is from",
                () =>
                    ModelFinder.From(studio, places) == "LM Studio"
                    && ModelFinder.From(own, places) == "Models folder"
                    && ModelFinder.From(Path.Combine(root, "other", "x.gguf"), places) == "other"
            );
            T(
                "finder: a folder the user chose for Hugging Face",
                () =>
                    ModelFinder
                        .Places(home, home, home, n => n == "HF_HOME" ? Path.Combine(root, "hf") : null)
                        .Any(p => p.Folder == Path.Combine(root, "hf", "hub"))
                    && ModelFinder.Places(home, home, home, n => "../here").All(p => p.Folder != "../here")
            );
            string desk = Put(good, "Desktop", "local-llm", "models", "desk.gguf"),
                hidden = Put(good, ".tools", "deep", "hidden.gguf");
            Put(good, "Desktop", "node_modules", "x", "no.gguf");
            Put(good, ".Trash", "old.gguf");
            HashSet<string> Look(bool quick, System.Threading.CancellationToken stop = default, int ms = 60000)
            {
                var got = new HashSet<string>();
                ModelSearch.Walk(new[] { home }, quick, p => got.Add(p), _ => { }, stop, 0, ms);
                return got;
            }
            T("search: a short look finds a model on the desktop, and leaves hidden folders out", () => Look(true) is var q && q.Contains(desk) && q.Contains(own) && !q.Contains(hidden));
            T(
                "search: every folder, but not the trash and the parts of programs",
                () => Look(false) is var all && all.IsSupersetOf(new[] { desk, hidden, own, studio }) && !all.Any(p => p.Contains("node_modules") || p.Contains(".Trash") || p.Contains("mmproj") || p.Contains("broken"))
            );
            T("search: it ends when it is stopped or out of time", () => Look(false, new System.Threading.CancellationToken(true)).Count == 0 && Look(true, default, -1).Count == 0);
            if (Os.Mac)
                T(
                    "search: names from the index are checked like any other",
                    () => ModelSearch.Listed(desk + "\0" + Path.Combine(home, ".Trash", "old.gguf") + "\0/no/such.gguf\0../x.gguf\0" + Path.Combine(home, "models", "notes.txt") + "\0", 0).SequenceEqual(new[] { desk }) && ModelSearch.Listed(null, 0).Count == 0
                );
            if (Os.Mac)
                T(
                    "finder: a cache with links counts each file once and follows no folder link",
                    () =>
                    {
                        string blob = Put(good, ".cache", "huggingface", "hub", "m", "blobs", "abc");
                        foreach (string snapshot in new[] { "1", "2" })
                        {
                            string dir = Path.Combine(home, ".cache", "huggingface", "hub", "m", "snapshots", snapshot);
                            Directory.CreateDirectory(dir);
                            File.CreateSymbolicLink(Path.Combine(dir, "three.gguf"), blob);
                        }
                        Directory.CreateSymbolicLink(Path.Combine(home, "models", "link"), Path.Combine(home, "elsewhere"));
                        var found = Found();
                        return found.Count == 3
                            && found.Count(f => f.EndsWith("three.gguf")) == 1
                            && !found.Any(f => f.Contains("private"));
                    }
                );
            if (Os.Mac)
                T(
                    "finder: a removed model does not come back through another link to the same file",
                    () =>
                    {
                        var library = new ModelLibrary(Path.Combine(root, "links.json"), Path.Combine(root, "own"));
                        library.AddFound(new[] { own });
                        library.Remove(library.Entries.Single().Id, false);
                        string link = Path.Combine(root, "again.gguf");
                        File.CreateSymbolicLink(link, own);
                        return !library.AddFound(new[] { link }) && library.Entries.Count == 0;
                    }
                );
            T(
                "finder: on the list once, off the list for good, and the file stays",
                () =>
                {
                    var library = new ModelLibrary(store, Path.Combine(root, "own"));
                    bool first = library.AddFound(new[] { own, studio }),
                        second = library.AddFound(new[] { own, studio });
                    string id = library.Entries.First(e => e.Path == own).Id;
                    bool gone = library.Remove(id, true);
                    library.Save();
                    var again = new ModelLibrary(store, Path.Combine(root, "own"));
                    again.Load();
                    bool third = again.AddFound(new[] { own, studio });
                    return first
                        && !second
                        && gone
                        && !third
                        && File.Exists(own)
                        && again.Entries.Single().Path == studio
                        && again.Find(id) == null
                        && again.Add(own, out _) != null
                        && again.Entries.Count == 2;
                }
            );
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
