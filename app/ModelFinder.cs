using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

// Finds the GGUF models that are on this computer already: in "models" of the home folder and where the usual model programs
// keep theirs. It only looks, and only there. The rest of the computer: app/ModelSearch.cs.
static class ModelFinder
{
    public sealed record Place(string Name, string Folder);

    const int MaxDepth = 7,
        MaxLooked = 20000,
        MaxFound = 100;
    public const long MinSize = 50L * 1024 * 1024; // smaller files are parts and helpers of models

    public static List<Place> Places(string home, string roaming, string local, Func<string, string> variable)
    {
        string At(params string[] parts) => Path.Combine(parts);
        var list = new List<Place>
        {
            new("Models folder", At(home, "models")),
            new("LM Studio", At(home, ".lmstudio", "models")),
            new("LM Studio", At(home, ".cache", "lm-studio", "models")),
            new("Hugging Face", At(home, ".cache", "huggingface", "hub")),
            new("llama.cpp", Os.Mac ? At(home, "Library", "Caches", "llama.cpp") : At(local, "llama.cpp")),
            new("Jan", Os.Mac ? At(home, "Library", "Application Support", "Jan", "data") : At(roaming, "Jan", "data")),
            new("GPT4All", Os.Mac ? At(home, "Library", "Application Support", "nomic.ai", "GPT4All") : At(local, "nomic.ai", "GPT4All")),
        };
        // the folders a user chose for these programs
        if (variable("HF_HUB_CACHE") is string hub && hub.Length > 0)
            list.Add(new("Hugging Face", hub));
        else if (variable("HF_HOME") is string hf && hf.Length > 0)
            list.Add(new("Hugging Face", At(hf, "hub")));
        if (variable("LLAMA_CACHE") is string cache && cache.Length > 0)
            list.Add(new("llama.cpp", cache));
        return list.Where(p => SafePath.IsPlainFilePath(p.Folder)).ToList();
    }

    // Links to folders are not followed; a link to a file is, as in the cache of Hugging Face, and each file counts once.
    public static List<string> Find(IEnumerable<Place> places, long minSize = MinSize)
    {
        var found = new List<string>();
        var files = new HashSet<string>(Os.Mac ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
        int looked = 0;
        foreach (var place in places)
        {
            var rest = new Stack<(string dir, int depth)>();
            rest.Push((place.Folder, 0));
            while (rest.Count > 0 && looked < MaxLooked && found.Count < MaxFound)
            {
                var (dir, depth) = rest.Pop();
                try
                {
                    foreach (var item in new DirectoryInfo(dir).EnumerateFileSystemInfos())
                    {
                        if (++looked >= MaxLooked || found.Count >= MaxFound)
                            break;
                        if (item is DirectoryInfo sub)
                        {
                            if (depth < MaxDepth && sub.LinkTarget == null)
                                rest.Push((sub.FullName, depth + 1));
                        }
                        else if (
                            item.Name.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase)
                            && Fits(item.FullName, minSize) is FileInfo file
                            && files.Add(file.FullName)
                        )
                            found.Add(item.FullName);
                    }
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException)
                {
                    // not there, or not ours to read
                }
            }
        }
        return found;
    }

    // The file with the data when this is a model that Chilli can run, else null. The path can come from anywhere.
    public static FileInfo Fits(string path, long minSize)
    {
        return EngineCore.PathOk(path) && ModelLibrary.Usable(path) is FileInfo file && file.Length >= minSize && !OnlyInCloud(file) && IsModel(Path.GetFileName(path), file)
            ? file
            : null;
    }

    // reading a file that OneDrive keeps in the cloud would download all of it
    static bool OnlyInCloud(FileInfo file)
    {
        const FileAttributes RecallOnRead = (FileAttributes)0x400000;
        return (file.Attributes & (RecallOnRead | FileAttributes.Offline)) != 0;
    }

    // While it lives, a file that macOS keeps in iCloud cannot be read by this thread, instead of being downloaded
    readonly struct OnlyHere : IDisposable
    {
        const int DatalessFiles = 3,
            ThisThread = 1,
            Off = 1;

        [System.Runtime.InteropServices.DllImport("libc")]
        static extern int setiopolicy_np(int type, int scope, int policy);

        public OnlyHere()
        {
            if (Os.Mac)
                setiopolicy_np(DatalessFiles, ThisThread, Off);
        }

        public void Dispose()
        {
            if (Os.Mac)
                setiopolicy_np(DatalessFiles, ThisThread, 0);
        }
    }

    // The part for pictures lies beside many models and cannot run alone, and a model in several files is not supported
    static bool IsModel(string name, FileInfo file)
    {
        if (name.Contains("mmproj", StringComparison.OrdinalIgnoreCase))
            return false;
        try
        {
            using var here = new OnlyHere();
            using var f = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var info = GgufFile.Read(f);
            return info != null && info.SplitCount <= 1 && info.Architecture != "clip";
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            return false; // the files beside it are still looked at
        }
    }

    // the program a file belongs to, or the name of its folder
    public static string From(string path, IEnumerable<Place> places)
    {
        var place = places.FirstOrDefault(p => path.StartsWith(Os.NoEnd(p.Folder) + Os.Sep, Os.Names));
        return place?.Name ?? TextClean.Clean(Path.GetFileName(Path.GetDirectoryName(path) ?? ""), 60);
    }
}
