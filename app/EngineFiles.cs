using System;
using System.Collections.Generic;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

// The files of the built-in engine: one fixed release of llama.cpp (MIT licence), loaded on first use and checked against the
// checksum written here. A new release needs a new version of Chilli, so nobody else decides which program runs.
static class EngineFiles
{
    public sealed class Archive
    {
        public string Name;
        public string Sha256;
        public long Size;
    }

    public const string Release = "b13747";
    const string Base = "https://github.com/ggml-org/llama.cpp/releases/download/" + Release + "/";

    // where GitHub sends a download
    static readonly string[] Hosts = { "github.com", "release-assets.githubusercontent.com", "objects.githubusercontent.com" };
    const long MaxUnpacked = 400L << 20;
    const int MaxFiles = 200;

    // Only what the server needs; the archive also holds some thirty other tools
    static readonly Regex Wanted = new Regex(
        @"^(llama-server(\.exe)?|LICENSE[A-Za-z0-9._-]*|lib[A-Za-z0-9._+-]+\.dylib|[A-Za-z0-9._+-]+\.dll)\z",
        RegexOptions.CultureInvariant
    );

    // null = there is no engine for this computer
    public static Archive For(bool mac, Architecture cpu)
    {
        if (mac)
            return cpu == Architecture.Arm64
                ? Of("macos-arm64.tar.gz", "87464f483e936986ea70a4b7c195ee1ef73f6a9afefcd998168e7682752dadd9", 17927314)
                : null;
        return cpu == Architecture.X64
                ? Of("win-vulkan-x64.zip", "d59fc922d5e0a133ea489d1167b1887c5b1e890160aa5a9b499b4d7e013b6b62", 31199959)
            : cpu == Architecture.Arm64
                ? Of("win-vulkan-arm64.zip", "6b469075668f117caf99a4b8da85cbc298edd4d264589c4497f662701ec46748", 20387296)
            : null;
    }

    static Archive Of(string end, string sha256, long size)
    {
        return new Archive
        {
            Name = "llama-" + Release + "-bin-" + end,
            Sha256 = sha256,
            Size = size,
        };
    }

    static string Program
    {
        get { return Os.Mac ? "llama-server" : "llama-server.exe"; }
    }

    // the engine program of this release, or null. Its folder gets its name only when everything is unpacked
    public static string Installed(string dir)
    {
        string home = Path.Combine(dir, Release),
            program = Path.Combine(home, Program);
        return File.Exists(program) && new DirectoryInfo(home).LinkTarget == null && new FileInfo(program).LinkTarget == null
            ? program
            : null;
    }

    public static async Task Install(string dir, IProgress<int> percent, CancellationToken stop)
    {
        if (Installed(dir) != null)
            return;
        var archive =
            For(Os.Mac, RuntimeInformation.OSArchitecture)
            ?? throw new ModelDownloadException("computer", "There is no engine for this computer.");
        string file = Path.Combine(dir, archive.Name);
        int last = -1;
        var bytes = new Direct(n =>
        {
            int p = (int)Math.Min(100, n * 100 / archive.Size);
            if (p != last)
                percent?.Report(last = p);
        });
        await ModelDownload.Get(Base + archive.Name, archive.Sha256, archive.Size, file, bytes, stop, null, Hosts).ConfigureAwait(false);
        string part = Path.Combine(dir, "unpack-" + Guid.NewGuid().ToString("N"));
        try
        {
            Os.PrivateDir(part);
            // opened once and checked while open: what is unpacked is what was checked
            using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(f), Convert.FromHexString(archive.Sha256)))
                    throw new ModelDownloadException("changed", "The engine does not match its checksum.");
                f.Position = 0;
                if (archive.Name.EndsWith(".zip", StringComparison.Ordinal))
                    Unzip(f, part);
                else
                    Untar(f, part);
            }
            if (!File.Exists(Path.Combine(part, Program)))
                throw new InvalidDataException("The engine archive has no server.");
            string home = Path.Combine(dir, Release);
            if (Directory.Exists(home))
                Directory.Delete(home, true); // incomplete: Installed said no
            Directory.Move(part, home);
        }
        finally
        {
            if (Directory.Exists(part))
                Directory.Delete(part, true);
            File.Delete(file);
        }
    }

    sealed class Direct : IProgress<long>
    {
        readonly Action<long> action;

        public Direct(Action<long> action)
        {
            this.action = action;
        }

        public void Report(long value)
        {
            action(value);
        }
    }

    // The last part of a name in an archive when it is one we want, else null. Folders in the archive are not made
    internal static string Plain(string entry)
    {
        string name = (entry ?? "").Replace('\\', '/');
        name = name.Substring(name.LastIndexOf('/') + 1);
        return Wanted.IsMatch(name) ? name : null;
    }

    internal static void Unzip(Stream archive, string dir)
    {
        using var zip = new ZipArchive(archive, ZipArchiveMode.Read, true);
        long left = MaxUnpacked;
        int files = 0;
        foreach (var e in zip.Entries)
        {
            string name = Plain(e.FullName);
            if (name == null)
                continue;
            if (++files > MaxFiles)
                throw new InvalidDataException("too many files");
            using var from = e.Open();
            left = Save(from, Path.Combine(dir, name), left);
        }
    }

    internal static void Untar(Stream archive, string dir)
    {
        using var plain = new GZipStream(archive, CompressionMode.Decompress, true);
        using var tar = new TarReader(plain, true);
        var links = new Dictionary<string, string>();
        long left = MaxUnpacked;
        int files = 0;
        while (tar.GetNextEntry() is TarEntry e)
        {
            string name = Plain(e.Name);
            if (name == null)
                continue;
            if (++files > MaxFiles)
                throw new InvalidDataException("too many files");
            if (e.EntryType == TarEntryType.SymbolicLink)
            {
                // only to a file beside it
                if (Plain(e.LinkName) != e.LinkName)
                    throw new InvalidDataException("a link leads out of the archive");
                links[name] = e.LinkName;
            }
            else if (e.EntryType == TarEntryType.RegularFile || e.EntryType == TarEntryType.V7RegularFile)
            {
                using var empty = new MemoryStream();
                string to = Path.Combine(dir, name);
                left = Save(e.DataStream ?? empty, to, left);
                if (Os.Mac)
                    File.SetUnixFileMode(to, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
            else
                throw new InvalidDataException("an entry that is no file");
        }
        // after the files, so that no file is ever written through a link
        foreach (var link in links)
            File.CreateSymbolicLink(Path.Combine(dir, link.Key), link.Value);
    }

    static long Save(Stream from, string path, long left)
    {
        using var to = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        var part = new byte[1 << 16];
        for (int n; (n = from.Read(part, 0, part.Length)) > 0; )
        {
            left -= n;
            if (left < 0)
                throw new InvalidDataException("larger than expected");
            to.Write(part, 0, n);
        }
        return left;
    }
}
