using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

// "This computer": the arithmetic (app/SystemStats.cs), the readings (app/SystemReader.cs), the card of chilli-cli info
// (app/InfoCard.cs) and what an agent is refused (op "system" in app/UiAgentCore.cs).
static class SystemTests
{
    const long GB = 1024L * 1024 * 1024;
    static readonly DateTime T0 = new DateTime(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc);

    static string Plain(string line)
    {
        return Regex.Replace(line, "\x1b\\[[0-9;]*m", "");
    }

    static int Cells(string line)
    {
        return Plain(line).EnumerateRunes().Sum(r => InfoCard.Width(r.Value));
    }

    static SystemNow Sample()
    {
        return new SystemNow
        {
            Cores = 10,
            CpuPercent = 12.5,
            Processor = "Test chip",
            MemoryTotal = 16 * GB,
            MemoryUsed = 12 * GB,
            Disks = new List<DiskNow> { new DiskNow("Alex's backup", "Disk 1", 1000 * GB, 950 * GB) },
            BatteryPercent = 80,
            BatteryState = "charging",
        };
    }

    static InfoCard.Facts Facts(string processor = null)
    {
        var f = new InfoCard.Facts
        {
            Os = "macOS 26.0",
            Model = "A computer",
            Graphics = "A graphics card with a very long name that does not fit anywhere at all",
            Shell = "zsh",
            Theme = "midnight",
            Uptime = new TimeSpan(2, 3, 4, 0),
            Now = Sample(),
        };
        if (processor != null)
            f.Now.Processor = processor;
        return f;
    }

    public static void Run(Action<string, Func<bool>> T)
    {
        Maths(T);
        Readings(T);
        Card(T);
        Refusals(T);
    }

    static void Maths(Action<string, Func<bool>> T)
    {
        T("system: processor use is busy ticks over all ticks", () => SystemStats.CpuPercent((100, 1000), (350, 2000)) == 25.0);
        T(
            "system: no processor number without two readings or without time between them",
            () =>
                SystemStats.CpuPercent(null, (1, 2)) == null
                && SystemStats.CpuPercent((1, 2), null) == null
                && SystemStats.CpuPercent((5, 9), (5, 9)) == null
                && SystemStats.CpuPercent((9, 20), (5, 30)) == null
        );
        T(
            "system: Mac memory used is app, wired and compressed; purgeable is free",
            () => SystemStats.MacUsed(8 * GB, GB, 2 * GB, 3 * GB) == 12 * GB && SystemStats.MacUsed(1, 5, 2, 3) == 5
        );
        T(
            "system: the pressure levels of macOS",
            () =>
                SystemStats.PressureName(1) == "normal"
                && SystemStats.PressureName(2) == "warning"
                && SystemStats.PressureName(4) == "critical"
                && SystemStats.PressureName(-1) == null
        );
        var before = new Dictionary<int, ProcTime>
        {
            [1] = new ProcTime(1_000_000_000, T0.AddHours(-1)),
            [2] = new ProcTime(5_000_000_000, T0.AddHours(-1)),
        };
        var now = new Dictionary<int, ProcTime>
        {
            [1] = new ProcTime(3_000_000_000, T0.AddHours(-1)), // 2 s
            [2] = new ProcTime(9_000_000_000, T0.AddSeconds(1)), // the number was used again: 9 s of a new program
            [3] = new ProcTime(1_000_000_000, T0.AddSeconds(1)), // started in between: 1 s
            [4] = new ProcTime(7_000_000_000, T0.AddHours(-1)), // old, but first seen now: not counted
        };
        T(
            "system: a session's processor use is its programs' time over the whole computer",
            () => SystemStats.SessionCpu(new[] { 1, 3, 4 }, before, now, T0, T0.AddSeconds(2), 10) == 15.0
        );
        T(
            "system: a process number used again counts only as a new program",
            () => SystemStats.SessionCpu(new[] { 2 }, before, now, T0, T0.AddSeconds(2), 10) == 45.0
        );
        T(
            "system: never over 100, and unknown when nothing could be read",
            () =>
                SystemStats.SessionCpu(new[] { 1, 2, 3 }, before, now, T0, T0.AddSeconds(1), 1) == 100.0
                && SystemStats.SessionCpu(new[] { 4, 99 }, before, now, T0, T0.AddSeconds(2), 10) == null
                && SystemStats.SessionCpu(new[] { 1 }, before, now, T0, T0, 10) == null
        );
        T(
            "system: early warning once per episode, again only after memory was clearly fine",
            () =>
            {
                var w = new LowMemory();
                var steps = new[]
                {
                    LowMemory.Level.Fine,
                    LowMemory.Level.Low,
                    LowMemory.Level.Low,
                    LowMemory.Level.Between,
                    LowMemory.Level.Low,
                    LowMemory.Level.Fine,
                    LowMemory.Level.Low,
                };
                return string.Join("", steps.Select(s => w.Step(s) ? "!" : ".")) == ".!....!";
            }
        );
        T(
            "system: the Mac warns at the critical level only",
            () =>
                LowMemory.Mac(4) == LowMemory.Level.Low
                && LowMemory.Mac(2) == LowMemory.Level.Between
                && LowMemory.Mac(1) == LowMemory.Level.Fine
                && LowMemory.Mac(-1) == LowMemory.Level.Between
        );
        T(
            "system: Windows warns under 5 % available or over 95 % committed, never on unknown numbers",
            () =>
                LowMemory.Windows(GB / 2, 16 * GB, 8 * GB, 32 * GB) == LowMemory.Level.Low
                && LowMemory.Windows(8 * GB, 16 * GB, 31 * GB, 32 * GB) == LowMemory.Level.Low
                && LowMemory.Windows(GB, 16 * GB, 8 * GB, 32 * GB) == LowMemory.Level.Between
                && LowMemory.Windows(8 * GB, 16 * GB, 8 * GB, 32 * GB) == LowMemory.Level.Fine
                && LowMemory.Windows(0, 0, 0, 0) == LowMemory.Level.Between
        );
        T(
            "system: what could not be read is left out",
            () => SystemStats.Data(new SystemNow(), false).Count == 0 && SystemStats.Data(Sample(), false).ContainsKey("disks")
        );
        T(
            "system: for agents and scripts a disk has no name that somebody typed",
            () =>
            {
                string open = JsonSerializer.Serialize(SystemStats.Data(Sample(), false)),
                    shared = JsonSerializer.Serialize(SystemStats.Data(Sample(), true));
                return open.Contains("backup") && !shared.Contains("backup") && shared.Contains("Disk 1");
            }
        );
        T(
            "system: the text of chilli-cli system, names cleaned by the caller's rule",
            () =>
            {
                var data = SystemStats.Data(Sample(), true);
                data["sessions"] = new[]
                {
                    new
                    {
                        id = 3,
                        memory_bytes = 2 * GB,
                        cpu_percent = (double?)null,
                        processes = 4,
                    },
                };
                using (var d = JsonDocument.Parse(JsonSerializer.Serialize(data)))
                {
                    string text = SystemStats.Text(d.RootElement, x => "<" + x + ">");
                    return text.Contains("Processor       12.5% of 10 cores")
                        && text.Contains("Memory          12.0 GB of 16.0 GB used (75%)")
                        && text.Contains("<Disk 1>")
                        && text.Contains("3         2.0 GB     -          4");
                }
            }
        );
    }

    // against the computer the tests run on: only that the numbers are there and possible
    static void Readings(Action<string, Func<bool>> T)
    {
        var first = SystemReader.CpuTicks();
        System.Threading.Thread.Sleep(300);
        var now = SystemReader.Now(first, SystemReader.CpuTicks());
        T("system: processor use can be read", () => now.CpuPercent is >= 0 and <= 100 && now.Cores > 0);
        T("system: memory can be read", () => now.MemoryTotal > 0 && now.MemoryUsed > 0 && now.MemoryUsed <= now.MemoryTotal);
        T("system: a local disk can be read", () => now.Disks.Count > 0 && now.Disks.All(d => d.Total > 0 && d.Used <= d.Total));
        T("system: processor, system name and uptime", () => SystemReader.OsName().Length > 3 && SystemReader.Uptime() > TimeSpan.Zero);
        T(
            "system: the processor time of a process is in nanoseconds",
            () =>
            {
                // against .NET's own count of the same work, so a busy computer does not matter; a wrong unit is far off
                using var me = System.Diagnostics.Process.GetCurrentProcess();
                var a = SystemReader.Time(Environment.ProcessId);
                var from = me.TotalProcessorTime;
                long end = Environment.TickCount64 + 30_000;
                do me.Refresh();
                while ((me.TotalProcessorTime - from).TotalMilliseconds < 500 && Environment.TickCount64 < end);
                var b = SystemReader.Time(Environment.ProcessId);
                me.Refresh();
                double ratio = (b.CpuNs - a.CpuNs) / 1e6 / (me.TotalProcessorTime - from).TotalMilliseconds;
                return ratio > 0.5 && ratio < 2 && a.Started == b.Started && a.Started < DateTime.UtcNow;
            }
        );
        T("system: a process that is not there gives nothing", () => SystemReader.Time(int.MaxValue - 1) == null);
    }

    static void Card(Action<string, Func<bool>> T)
    {
        foreach (int columns in new[] { 60, 80, 120, 40, 20 })
        foreach (bool colour in new[] { true, false })
            T(
                "system: the card fits " + columns + " columns" + (colour ? " in colour" : ""),
                () => InfoCard.Render(Facts(), columns, colour).All(l => Cells(l) <= columns)
            );
        T(
            "system: from 60 columns the pepper stands beside the facts",
            () =>
                InfoCard.Render(Facts(), 60, false)[1].Contains("System") == false
                && InfoCard.Render(Facts(), 60, false).Any(l => l.Contains('█') && l.Contains("System"))
        );
        T(
            "system: when narrower the pepper is above",
            () => !InfoCard.Render(Facts(), 59, false).Any(l => l.Contains('█') && l.Contains("System"))
        );
        T(
            "system: the card starts with the name and version, and the pepper stands in the middle",
            () =>
            {
                var f = Facts();
                f.Version = "1.2.3";
                var lines = InfoCard.Render(f, 80, false);
                int first = lines.FindIndex(l => l.Contains('▄') || l.Contains('█')),
                    last = lines.FindLastIndex(l => l.Contains('▀') || l.Contains('█'));
                return lines[0].Contains("Chilli Terminal  1.2.3") && Math.Abs(first - (lines.Count - 1 - last)) <= 1;
            }
        );
        T("system: without colour not one control character", () => InfoCard.Render(Facts(), 80, false).All(l => !l.Contains('\x1b')));
        T(
            "system: the eight colours of the theme and coloured bars when in colour",
            () =>
            {
                string all = string.Join("\n", InfoCard.Render(Facts(), 80, true));
                return Enumerable.Range(30, 8).All(c => all.Contains("\x1b[" + c + "m●")) && all.Contains("\x1b[38;5;160m━");
            }
        );
        T(
            "system: wide characters are counted as two cells",
            () =>
                InfoCard.Width('漢') == 2
                && InfoCard.Width(0x301) == 0
                && InfoCard.Fit("漢字漢字", 5) == "漢字…"
                && InfoCard.Render(Facts(string.Concat(Enumerable.Repeat("処理装置", 20))), 60, true).All(l => Cells(l) <= 60)
        );
        T(
            "system: a name cannot move the cursor or set the title",
            () => InfoCard.Render(Facts("evil\x1b]0;x\a\u202Echip"), 80, false).All(l => !l.Contains('\x1b') && !l.Contains('\u202E'))
        );
        T(
            "system: no user or computer name unless asked",
            () =>
            {
                var f = Facts();
                string without = string.Join("\n", InfoCard.Render(f, 80, false));
                f.Title = "alex@laptop";
                return !without.Contains('@') && string.Join("\n", InfoCard.Render(f, 80, false)).Contains("alex@laptop");
            }
        );
    }

    static void Refusals(Action<string, Func<bool>> T)
    {
        bool control = true,
            system = true;
        int read = 0;
        var now = new DateTime(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc);
        var server = new UiAgentServer(
            new UiAgentHost
            {
                Enabled = () => control,
                SystemOn = () => system,
                System = () =>
                {
                    read++;
                    return UiAgentCore.Ok(new { cores = 1 });
                },
                Now = () => now = now.AddMilliseconds(100),
            },
            "unused"
        );
        string Ask(string json = "{\"op\":\"system\"}")
        {
            using (var d = JsonDocument.Parse(server.Handle(json)))
                return d.RootElement.GetProperty("ok").GetBoolean() ? "ok" : d.RootElement.GetProperty("error").GetString();
        }
        T("system: an agent gets the numbers while both switches are on", () => Ask() == "ok" && read == 1);
        T(
            "system: refused and not read with its own switch off",
            () =>
            {
                system = false;
                return Ask() == "disabled" && read == 1;
            }
        );
        T(
            "system: refused and not read with agent control off",
            () =>
            {
                system = true;
                control = false;
                return Ask() == "disabled" && read == 1;
            }
        );
        T(
            "system: a host that does not say the switch is on refuses",
            () => !new UiAgentHost().SystemOn() && new UiAgentHost().System().Contains("\"ok\":false")
        );
        string dir = Path.Combine(Path.GetTempPath(), "chilli-system-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, "sw.json");
        try
        {
            T(
                "system: the switch is on from the start, kept off, and off with a damaged file or config.json",
                () =>
                {
                    bool start = new AgentAccess(file).Start("system", null) && !new AgentAccess(file).Start("system", false);
                    new AgentAccess(file).Set("system", false);
                    bool kept = !new AgentAccess(file).Start("system", null);
                    File.WriteAllText(file, "{broken");
                    return start && kept && !new AgentAccess(file).Start("system", null);
                }
            );
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
