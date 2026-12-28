using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

// The plan limits of Codex for the status bar. Codex writes them into its session records,
// <CODEX_HOME>/sessions/year/month/day/rollout-*.jsonl, as "token_count" events. Only the end of the newest records is read,
// and only numbers leave this file. The format changes between versions of Codex: what is missing or odd stays unknown.
static class CodexUsage
{
    public const int MaxTail = 256 * 1024;
    const int MaxFiles = 5, // the newest record may hold no numbers yet
        MaxDays = 60,
        MaxNames = 2000,
        FiveHours = 300,
        Week = 7 * 24 * 60,
        MaxAheadSeconds = 8 * 24 * 3600;

    public sealed class Window
    {
        public double? used { get; set; } // percent
        public long? resets { get; set; } // seconds since 1970
    }

    public sealed class Reading
    {
        public long at { get; set; } // when Codex wrote the numbers, 0 = not said
        public Window five { get; set; }
        public Window week { get; set; }
    }

    public static string Home()
    {
        string own = Environment.GetEnvironmentVariable("CODEX_HOME");
        return !string.IsNullOrEmpty(own) && SafePath.IsLocalDrivePath(own)
            ? own
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
    }

    // The numbers of the newest record that has some, or null.
    public static Reading Read(string home)
    {
        try
        {
            foreach (var file in Newest(Path.Combine(home, "sessions")))
            {
                string[] lines = Tail(file);
                for (int i = lines.Length - 1; i >= 0; i--)
                    if (Parse(lines[i]) is { } found)
                        return found;
            }
        }
        catch { } // a record that cannot be read: unknown
        return null;
    }

    static IEnumerable<string> SubFolders(string dir)
    {
        return Directory.EnumerateDirectories(dir).OrderByDescending(Path.GetFileName, StringComparer.Ordinal);
    }

    // newest by time of writing: a session that was resumed goes on in the record of its first day
    static List<FileInfo> Newest(string root)
    {
        var all = new List<FileInfo>();
        if (!Directory.Exists(root))
            return all;
        foreach (var day in SubFolders(root).SelectMany(SubFolders).SelectMany(SubFolders).Take(MaxDays))
        {
            all.AddRange(new DirectoryInfo(day).EnumerateFiles("rollout-*.jsonl").Take(MaxNames - all.Count));
            if (all.Count >= MaxNames)
                break;
        }
        // a link could lead anywhere, also to a file that never ends
        return all.Where(f => f.LinkTarget == null && f.Length > 0).OrderByDescending(f => f.LastWriteTimeUtc).Take(MaxFiles).ToList();
    }

    static string[] Tail(FileInfo file)
    {
        using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        long from = Math.Max(0, stream.Length - MaxTail);
        stream.Position = from;
        var bytes = new byte[(int)(stream.Length - from)];
        int got = stream.ReadAtLeast(bytes, bytes.Length, false);
        string[] lines = Encoding.UTF8.GetString(bytes, 0, got).Split('\n');
        return from > 0 && lines.Length > 0 ? lines[1..] : lines; // the first line is cut
    }

    // One line of a record, or null when it does not carry the limits.
    public static Reading Parse(string line)
    {
        if (!line.Contains("\"token_count\"", StringComparison.Ordinal) || !line.Contains("\"rate_limits\"", StringComparison.Ordinal))
            return null;
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (
                !Object(root, "payload", out var payload)
                || Text(payload, "type") != "token_count"
                || !Object(payload, "rate_limits", out var limits)
            )
                return null;
            // some plans have limits of their own for one model: those are not the general ones
            string id = Text(limits, "limit_id");
            if (id != null && id != "codex")
                return null;
            long at = DateTimeOffset.TryParse(
                Text(root, "timestamp"),
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal,
                out var time
            )
                ? time.ToUnixTimeSeconds()
                : 0;
            var reading = new Reading { at = at };
            foreach (string name in new[] { "primary", "secondary" })
            {
                if (!Object(limits, name, out var w) || Number(w, "window_minutes") is not { } minutes)
                    continue; // which window it is, is not guessed
                if (Math.Abs(minutes - FiveHours) <= 1)
                    reading.five = WindowOf(w, at);
                else if (Math.Abs(minutes - Week) <= 1)
                    reading.week = WindowOf(w, at);
            }
            return reading;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return null; // a line that is still being written, or a broken \u escape in a text
        }
    }

    static Window WindowOf(JsonElement w, long at)
    {
        double? used = Number(w, "used_percent");
        double? resets = Number(w, "resets_at");
        if (resets == null && at > 0 && Number(w, "resets_in_seconds") is { } left && left >= 0 && left <= MaxAheadSeconds)
            resets = at + left; // older versions
        bool plausible = resets > 1_600_000_000 && resets < 100_000_000_000 && (at == 0 || resets <= at + MaxAheadSeconds);
        return new Window { used = used >= 0 && used <= 1000 ? used : null, resets = plausible ? (long)resets.Value : null };
    }

    static bool Object(JsonElement of, string name, out JsonElement value)
    {
        value = default;
        return of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Object;
    }

    static string Text(JsonElement of, string name)
    {
        return of.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }

    static double? Number(JsonElement of, string name)
    {
        return of.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d) && double.IsFinite(d)
            ? d
            : null;
    }
}
