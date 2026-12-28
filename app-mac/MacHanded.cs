using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

// The rules for what macOS hands over to the default terminal (script files, programs, ssh links) and for becoming it.
// No window code, so all of it is tested (tests/cs/MacTests.cs). The window part is MacDefault.cs.

// ssh://[user@]host[:port]. Any app and any web page can send one, so only this narrow form is taken and nothing is cleaned.
sealed record SshLink(string User, string Host, int Port) // User null and Port 0 = ssh decides
{
    const int MaxLink = 512;

    static readonly Regex Form = new Regex(
        @"^ssh://(?:(?<user>[A-Za-z0-9_][A-Za-z0-9._-]{0,63})@)?(?:\[(?<six>[0-9A-Fa-f:.]{2,45})\]|(?<host>[A-Za-z0-9](?:[A-Za-z0-9._-]{0,251}[A-Za-z0-9])?))(?::(?<port>[0-9]{1,5}))?/?\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    );

    // null = refused: a password, a path, an option, %-encoding, or anything that starts with a dash
    public static SshLink Parse(string url)
    {
        if (url == null || url.Length > MaxLink || url.Any(c => c < 0x21 || c > 0x7e))
            return null;
        var m = Form.Match(url);
        if (!m.Success)
            return null;
        string host = m.Groups["host"].Value,
            six = m.Groups["six"].Value;
        if (six.Length > 0)
        {
            if (!IPAddress.TryParse(six, out var ip) || ip.AddressFamily != AddressFamily.InterNetworkV6)
                return null;
            host = six;
        }
        int port = 0;
        if (m.Groups["port"].Success)
        {
            port = int.Parse(m.Groups["port"].Value);
            if (port < 1 || port > 65535)
                return null;
        }
        return new SshLink(m.Groups["user"].Success ? m.Groups["user"].Value : null, host, port);
    }

    // separate arguments, and "--" so that the host is never read as an option
    public List<string> Arguments()
    {
        var a = new List<string>();
        if (Port > 0)
            a.AddRange(new[] { "-p", Port.ToString() });
        if (User != null)
            a.AddRange(new[] { "-l", User });
        a.Add("--");
        a.Add(Host);
        return a;
    }
}

enum HandedKind
{
    Run, // may run after a yes
    NotMarked, // a .command file without the "may be started" mark
    Downloaded, // from the internet: Chilli does not run it
}

// A file that a terminal would run when it is opened. Path = the real file, with a link followed; Given = what was handed.
sealed record HandedFile(HandedKind Kind, string Path, string Given, string Stamp)
{
    const string Quarantine = "com.apple.quarantine";

    static bool Command(string p)
    {
        string e = System.IO.Path.GetExtension(p).ToLowerInvariant();
        return e == ".command" || e == ".tool";
    }

    // null = not such a file: it opens as every other file does
    public static HandedFile Look(string path)
    {
        try
        {
            if (!SafePath.IsPlainFilePath(path) || !File.Exists(path))
                return null;
            string real = new FileInfo(path).ResolveLinkTarget(true)?.FullName ?? path;
            var file = new FileInfo(real);
            if (!SafePath.IsPlainFilePath(real) || !file.Exists)
                return null;
            bool runs = ProgPath.Runs(real),
                program = System.IO.Path.GetExtension(path).Length == 0 && System.IO.Path.GetExtension(real).Length == 0 && runs;
            if (!program && !Command(path) && !Command(real))
                return null;
            var kind =
                MacNative.HasAttribute(path, Quarantine) || MacNative.HasAttribute(real, Quarantine) ? HandedKind.Downloaded
                : runs ? HandedKind.Run
                : HandedKind.NotMarked;
            // what was shown must be what runs: looked at again after the yes
            return new HandedFile(kind, real, path, file.Length + " " + file.LastWriteTimeUtc.Ticks + " " + file.CreationTimeUtc.Ticks);
        }
        catch
        {
            return null;
        }
    }
}

sealed record Question(string Key, string Title, string Text, string Yes, Action Go, bool OwnClick = false);

// Questions wait here, one is shown at a time. A web page can send links as fast as it likes, so both the number that waits
// and the number per minute are limited.
sealed class Questions
{
    public const int MaxWaiting = 3,
        PerMinute = 10;
    const long MinuteMs = 60000,
        WarnEveryMs = 5000;
    long warnedAt = -WarnEveryMs;
    readonly List<Question> waiting = new List<Question>();
    readonly Queue<long> taken = new Queue<long>();

    // may a refusal be shown now?
    public bool MayWarn(long now)
    {
        if (now - warnedAt < WarnEveryMs)
            return false;
        warnedAt = now;
        return true;
    }

    public Question First => waiting.Count > 0 ? waiting[0] : null;

    // false = dropped
    public bool Add(Question q, long now)
    {
        if (waiting.Any(x => x.Key == q.Key))
            return true; // asked already
        while (taken.Count > 0 && now - taken.Peek() >= MinuteMs)
            taken.Dequeue();
        // the user's own click is never crowded out by links
        if (!q.OwnClick && (waiting.Count >= MaxWaiting || taken.Count >= PerMinute))
            return false;
        if (!q.OwnClick)
            taken.Enqueue(now);
        waiting.Add(q);
        return true;
    }

    public void Done()
    {
        if (waiting.Count > 0)
            waiting.RemoveAt(0);
    }
}

// What macOS knows about default apps. The real one is in MacDefault.cs; tests use a stand-in and change nothing.
interface IDefaultApps
{
    string Get(string what); // the id of the app, or null
    Task<string> Set(string what, string app); // null, or why not
    string Name(string app);
}

// "Make Chilli the default terminal", and the way back to the apps that were there before.
sealed class DefaultTerminal
{
    public const string Terminal = "com.apple.Terminal",
        Ssh = "ssh:";

    // The types of Info.plist and the one scheme. Shell scripts (.sh) are left to the editor, as Apple's Terminal does.
    public static readonly string[] What = { "com.apple.terminal.shell-script", "public.unix-executable", Ssh };

    static readonly Regex AppId = new Regex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,200}\z");
    readonly IDefaultApps apps;
    readonly string self,
        file;

    public DefaultTerminal(IDefaultApps apps, string self, string file)
    {
        this.apps = apps;
        this.self = self;
        this.file = file;
    }

    bool Mine(string what) => string.Equals(apps.Get(what), self, StringComparison.OrdinalIgnoreCase);

    // "yes", "part" or "no"
    public string State()
    {
        int n = What.Count(Mine);
        return n == What.Length ? "yes"
            : n > 0 ? "part"
            : "no";
    }

    // the names of the apps that "go back" would bring
    public string BackName()
    {
        var saved = Saved();
        return string.Join(" and ", What.Select(w => apps.Name(saved.GetValueOrDefault(w) ?? Terminal)).Distinct());
    }

    Dictionary<string, string> Saved()
    {
        var saved = new Dictionary<string, string>();
        try
        {
            using (var d = JsonDocument.Parse(SafeFile.ReadCapped(file)))
                foreach (var p in d.RootElement.EnumerateObject())
                {
                    string app = p.Value.GetString();
                    if (What.Contains(p.Name) && app != null && AppId.IsMatch(app))
                        saved[p.Name] = app;
                }
        }
        catch { } // none yet, or not readable: back means Apple's Terminal
        return saved;
    }

    // null, or why it did not work
    public async Task<string> Make()
    {
        var saved = Saved();
        foreach (var what in What)
            if (!Mine(what))
                saved[what] = apps.Get(what) ?? Terminal;
        SafeFile.WriteAtomic(file, JsonSerializer.Serialize(saved)); // first, so a stop in between keeps the way back
        string error = null;
        foreach (var what in What.Where(w => !Mine(w)))
            error = await apps.Set(what, self) ?? error;
        return error;
    }

    // only what is still Chilli's: a later choice of the user stays
    public async Task<string> Back()
    {
        var saved = Saved();
        string error = null;
        foreach (var what in What.Where(Mine))
        {
            string before = saved.GetValueOrDefault(what) ?? Terminal;
            string failed = await apps.Set(what, before);
            if (failed != null && before != Terminal)
                failed = await apps.Set(what, Terminal); // the old app is gone
            error = failed ?? error;
        }
        return error;
    }
}
