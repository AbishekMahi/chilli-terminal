using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// Downloading a version ahead of time (app/UpdateAhead.cs, UpdateCore.Download) with a made-up GitHub.
static class UpdateAheadTests
{
    // releases by version; drop = the connection breaks after that many bytes
    sealed class Feed : HttpMessageHandler
    {
        public readonly Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>();
        public string WrongSumFor;
        public int Drop = -1,
            Loads;
        public long From = -1;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var parts = request.RequestUri.AbsolutePath.Split('/');
            string v = parts[^2].Substring(1),
                name = parts[^1];
            var answer = new HttpResponseMessage(Files.ContainsKey(v) ? HttpStatusCode.OK : HttpStatusCode.NotFound);
            if (!Files.ContainsKey(v))
                return Task.FromResult(answer);
            byte[] all = Files[v];
            if (name == "SHA256SUMS.txt")
            {
                string sum = WrongSumFor == v ? new string('0', 64) : Convert.ToHexString(SHA256.HashData(all));
                answer.Content = new StringContent(sum.ToLowerInvariant() + "  " + UpdateCore.FileName(v) + "\n");
                return Task.FromResult(answer);
            }
            Loads++;
            From = request.Headers.Range?.Ranges.First().From ?? -1;
            int at = From > 0 ? (int)From : 0;
            var rest = all.Skip(at).ToArray();
            if (at > 0)
                answer.StatusCode = HttpStatusCode.PartialContent;
            answer.Content = Drop >= 0 ? new StreamContent(new Broken(rest, Drop)) : new ByteArrayContent(rest);
            answer.Content.Headers.ContentLength = rest.Length;
            if (at > 0)
                answer.Content.Headers.ContentRange = new ContentRangeHeaderValue(at, all.Length - 1, all.Length);
            return Task.FromResult(answer);
        }
    }

    sealed class Broken : MemoryStream
    {
        int left;

        public Broken(byte[] data, int after)
            : base(data)
        {
            left = after;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct)
        {
            if (left <= 0)
                throw new IOException("the network is gone");
            int n = Read(buffer, offset, Math.Min(count, left));
            left -= n;
            return Task.FromResult(n);
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (left <= 0)
                throw new IOException("the network is gone");
            int n = Read(buffer.Span.Slice(0, Math.Min(buffer.Length, left)));
            left -= n;
            return new ValueTask<int>(n);
        }
    }

    static bool Throws(Action a)
    {
        try
        {
            a();
            return false;
        }
        catch
        {
            return true;
        }
    }

    static byte[] Get(Feed feed, string v, string dir)
    {
        using (
            var f = UpdateCore.Download(v, dir, null, CancellationToken.None, () => new HttpClient(feed, false)).GetAwaiter().GetResult()
        )
        using (var m = new MemoryStream())
        {
            f.CopyTo(m);
            return m.ToArray();
        }
    }

    static string[] Names(string dir)
    {
        return Directory.GetFiles(dir).Select(Path.GetFileName).OrderBy(x => x).ToArray();
    }

    public static void Run(Action<string, Func<bool>> T)
    {
        string tmp = Directory.CreateTempSubdirectory("chilli-ahead").FullName;
        var one = Encoding.UTF8.GetBytes(new string('a', 300000));
        var two = Encoding.UTF8.GetBytes(new string('b', 200000));
        var feed = new Feed();
        feed.Files["1.7.0"] = one;
        feed.Files["1.8.0"] = two;
        try
        {
            string Dir(string n) => Path.Combine(tmp, n);
            string name = UpdateCore.FileName("1.7.0");
            T(
                "ahead: the file is loaded once and then only checked",
                () =>
                {
                    string d = Dir("once");
                    feed.Loads = 0;
                    return Get(feed, "1.7.0", d).SequenceEqual(one) && Get(feed, "1.7.0", d).SequenceEqual(one) && feed.Loads == 1;
                }
            );
            T(
                "ahead: a file changed after its download is not used, it is loaded again",
                () =>
                {
                    string d = Dir("changed");
                    Get(feed, "1.7.0", d);
                    File.WriteAllText(Path.Combine(d, name), "evil");
                    feed.Loads = 0;
                    return Get(feed, "1.7.0", d).SequenceEqual(one) && feed.Loads == 1;
                }
            );
            T(
                "ahead: a whole file that was not renamed yet is used, nothing is asked for beyond its end",
                () =>
                {
                    string d = Dir("whole");
                    Get(feed, "1.7.0", d);
                    File.Move(Path.Combine(d, name), Path.Combine(d, name + UpdateCore.Part));
                    feed.Loads = 0;
                    return Get(feed, "1.7.0", d).SequenceEqual(one) && feed.Loads == 0 && Names(d).SequenceEqual(new[] { name });
                }
            );
            T(
                "ahead: a wrong checksum leaves nothing",
                () =>
                {
                    string d = Dir("wrong");
                    feed.WrongSumFor = "1.7.0";
                    bool refused = Throws(() => Get(feed, "1.7.0", d));
                    feed.WrongSumFor = null;
                    return refused && Names(d).Length == 0;
                }
            );
            T(
                "ahead: a newer release replaces the one that waits",
                () =>
                {
                    string d = Dir("newer");
                    Get(feed, "1.7.0", d);
                    Get(feed, "1.8.0", d);
                    return Names(d).SequenceEqual(new[] { UpdateCore.FileName("1.8.0") });
                }
            );
            T(
                "ahead: no room on the disk, nothing is loaded",
                () =>
                {
                    string d = Dir("full");
                    var free = UpdateCore.FreeSpace;
                    UpdateCore.FreeSpace = _ => 1000;
                    try
                    {
                        return Throws(() => Get(feed, "1.7.0", d)) && Names(d).Length == 0;
                    }
                    finally
                    {
                        UpdateCore.FreeSpace = free;
                    }
                }
            );
            T(
                "ahead: the network drops, the next try goes on from there",
                () =>
                {
                    string d = Dir("drop");
                    feed.Drop = 100000;
                    bool failed = Throws(() => Get(feed, "1.7.0", d));
                    feed.Drop = -1;
                    bool kept = Names(d).SequenceEqual(new[] { name + UpdateCore.Part });
                    return failed && kept && Get(feed, "1.7.0", d).SequenceEqual(one) && feed.From == 100000 && Names(d).Length == 1;
                }
            );
            T(
                "ahead: a part that was changed is thrown away by the checksum",
                () =>
                {
                    string d = Dir("part");
                    Directory.CreateDirectory(d);
                    File.WriteAllText(Path.Combine(d, name + UpdateCore.Part), "evil");
                    return Throws(() => Get(feed, "1.7.0", d)) && Names(d).Length == 0 && Get(feed, "1.7.0", d).SequenceEqual(one);
                }
            );
            T(
                "ahead: a linked update folder is refused",
                () =>
                {
                    string real = Dir("real"),
                        link = Dir("link");
                    Directory.CreateDirectory(real);
                    if (OperatingSystem.IsWindows())
                        return true; // making a link needs rights a test does not have
                    Directory.CreateSymbolicLink(link, real);
                    return Throws(() => Get(feed, "1.7.0", link)) && Names(real).Length == 0;
                }
            );
            T(
                "ahead: turned off, the file goes",
                () =>
                {
                    string d = Dir("off");
                    Get(feed, "1.7.0", d);
                    File.WriteAllText(Path.Combine(d, "other.txt"), "not ours");
                    UpdateCore.Keep(d, null);
                    return Names(d).SequenceEqual(new[] { "other.txt" });
                }
            );
        }
        finally
        {
            try
            {
                Directory.Delete(tmp, true);
            }
            catch { }
        }

        UpdateCore.Release R(string v, bool setup = true) => new UpdateCore.Release { version = v, setup = setup };
        T(
            "ahead: only a newer, complete release; never an older one",
            () =>
                UpdateAhead.Target(new[] { R("1.8.0"), R("1.7.0") }, "1.6.0") == "1.8.0"
                && UpdateAhead.Target(new[] { R("1.8.0", false), R("1.7.0") }, "1.6.0") == "1.7.0"
                && UpdateAhead.Target(new[] { R("1.6.0"), R("1.5.0") }, "1.6.0") == null
                && UpdateAhead.Target(new[] { R("1.5.0") }, "1.6.0") == null
                && UpdateAhead.Target(new UpdateCore.Release[0], "1.6.0") == null
                && UpdateAhead.Target(null, "1.6.0") == null
        );
        T(
            "ahead: a folder of Scoop is left to Scoop",
            () =>
                UpdateAhead.FromScoop(@"C:\Users\a\scoop\apps\chilli\current\bin\Chilli.exe")
                && UpdateAhead.FromScoop(@"D:\tools\apps\chilli\current\bin\Chilli.exe", @"D:\tools\")
                && !UpdateAhead.FromScoop(@"D:\tools\chilli\bin\Chilli.exe", @"D:\tools")
                && !UpdateAhead.FromScoop(@"C:\Users\a\scoopy\apps\Chilli.exe", null, "")
                && UpdateAhead.WindowsCommand(@"C:\x\scoop\apps\chilli\1\bin\Chilli.exe", null) == UpdateAhead.Scoop
        );
        T(
            "ahead: a folder that cannot be written gets a command instead",
            () =>
            {
                string dir = Directory.CreateTempSubdirectory("chilli-ro").FullName;
                try
                {
                    bool open = UpdateAhead.Writable(dir) && UpdateAhead.WindowsCommand(@"C:\x\Chilli.exe", dir) == null;
                    string gone = Path.Combine(dir, "missing");
                    return open
                        && !UpdateAhead.Writable(gone)
                        && UpdateAhead.WindowsCommand(@"C:\x\Chilli.exe", gone) == UpdateAhead.Winget
                        && Directory.GetFileSystemEntries(dir).Length == 0;
                }
                finally
                {
                    Directory.Delete(dir);
                }
            }
        );
        T(
            "ahead: a connection that costs money is told apart",
            () =>
                !NetworkCost.Costs(0)
                && !NetworkCost.Costs(1)
                && !NetworkCost.Costs(0x20000)
                && new uint[] { 2, 4, 0x10000, 0x40000, 0x80000, 0x80001 }.All(NetworkCost.Costs)
        );
    }
}
