using System;
using System.Collections.Generic;

// What "This computer" says, and the arithmetic behind it. Plain values in, plain values out (the reading is in
// SystemReader.cs). A number that could not be read is null and is left out everywhere.
sealed class SystemNow
{
    public double? CpuPercent;
    public int Cores;
    public string Processor;
    public long? MemoryTotal,
        MemoryUsed,
        SwapUsed,
        SwapTotal,
        Committed,
        CommitLimit;
    public string Pressure; // "normal", "warning" or "critical": only macOS states one
    public List<DiskNow> Disks = new List<DiskNow>();
    public int? BatteryPercent;
    public string BatteryState;
}

// Name is for the user's own screen. PublicName says nothing that somebody typed (a volume can carry a person's name).
record DiskNow(string Name, string PublicName, long Total, long Used);

// processor time a process has used in all, and when it started (to tell a new process from a reused number)
record ProcTime(long CpuNs, DateTime Started);

static class SystemStats
{
    // share of all cores that was busy between two readings of the system's tick counters
    public static double? CpuPercent((long Busy, long Total)? before, (long Busy, long Total)? now)
    {
        if (before == null || now == null)
            return null;
        long total = now.Value.Total - before.Value.Total,
            busy = now.Value.Busy - before.Value.Busy;
        return total <= 0 || busy < 0 ? null : Round(Math.Min(100.0, 100.0 * busy / total));
    }

    // Activity Monitor's "Memory Used": app memory, wired and compressed. Purgeable memory counts as free.
    public static long MacUsed(long internalBytes, long purgeable, long wired, long compressed)
    {
        return Math.Max(0, internalBytes - purgeable) + wired + compressed;
    }

    public static string PressureName(long level)
    {
        return level == 1 ? "normal"
            : level == 2 ? "warning"
            : level == 4 ? "critical"
            : null;
    }

    // The share of the whole computer that a session's programs used between two readings, 0 to 100. A program that started
    // in between counts with all its time; one that started and ended in between is not seen.
    public static double? SessionCpu(
        IEnumerable<int> tree,
        IReadOnlyDictionary<int, ProcTime> before,
        IReadOnlyDictionary<int, ProcTime> now,
        DateTime beforeAt,
        DateTime nowAt,
        int cores
    )
    {
        double elapsedNs = (nowAt - beforeAt).TotalMilliseconds * 1e6;
        if (before == null || elapsedNs <= 0 || cores <= 0)
            return null;
        long used = 0;
        bool known = false;
        foreach (int pid in tree)
        {
            if (!now.TryGetValue(pid, out var is_))
                continue;
            if (before.TryGetValue(pid, out var was) && was.Started == is_.Started)
                used += Math.Max(0, is_.CpuNs - was.CpuNs);
            else if (is_.Started >= beforeAt)
                used += is_.CpuNs;
            else
                continue;
            known = true;
        }
        return known ? Round(Math.Min(100.0, 100.0 * used / (elapsedNs * cores))) : null;
    }

    static double Round(double v)
    {
        return Math.Round(v, 1, MidpointRounding.AwayFromZero);
    }

    // The same numbers for the panel and for chilli-cli. publicNames: nothing that somebody typed.
    public static Dictionary<string, object> Data(SystemNow s, bool publicNames)
    {
        var d = new Dictionary<string, object>();
        void Put(string key, object value)
        {
            if (value != null)
                d[key] = value;
        }
        Put("processor", s.Processor);
        Put("cores", s.Cores > 0 ? s.Cores : null);
        Put("cpu_percent", s.CpuPercent);
        Put("memory_total_bytes", s.MemoryTotal);
        Put("memory_used_bytes", s.MemoryUsed);
        Put("memory_pressure", s.Pressure);
        Put("swap_used_bytes", s.SwapUsed);
        Put("swap_total_bytes", s.SwapTotal);
        Put("committed_bytes", s.Committed);
        Put("commit_limit_bytes", s.CommitLimit);
        var disks = new List<object>();
        foreach (var x in s.Disks)
            disks.Add(
                new
                {
                    name = publicNames ? x.PublicName : x.Name,
                    total_bytes = x.Total,
                    used_bytes = x.Used,
                }
            );
        Put("disks", disks.Count > 0 ? disks : null);
        if (s.BatteryPercent != null)
            d["battery"] = new { percent = s.BatteryPercent, state = s.BatteryState };
        return d;
    }

    public static string Size(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double v = Math.Max(0, bytes);
        int unit = 0;
        for (; v >= 1024 && unit < units.Length - 1; unit++)
            v /= 1024;
        return v.ToString(unit < 3 || v >= 100 ? "0" : "0.0", System.Globalization.CultureInfo.InvariantCulture) + " " + units[unit];
    }

    // the answer of "chilli-cli system" as lines to read; the names are cleaned by the caller's helper
    public static string Text(System.Text.Json.JsonElement d, Func<string, string> clean)
    {
        var o = new System.Text.StringBuilder();
        long? N(System.Text.Json.JsonElement e, string key) =>
            e.TryGetProperty(key, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Number && v.TryGetInt64(out long n)
                ? n
                : null;
        string D(System.Text.Json.JsonElement e, string key) =>
            e.TryGetProperty(key, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Number
                ? v.GetDouble().ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)
                : null;
        string S(System.Text.Json.JsonElement e, string key) =>
            e.TryGetProperty(key, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? clean(v.GetString()) : null;
        void Line(string label, string value)
        {
            if (value != null)
                o.Append(label.PadRight(16)).Append(value).Append('\n');
        }
        void Used(string label, long? used, long? total)
        {
            if (used != null && total != null)
                Line(label, Size(used.Value) + " of " + Size(total.Value) + " used (" + Percent(used.Value, total.Value) + "%)");
        }
        long? cores = N(d, "cores");
        Line("Processor", D(d, "cpu_percent") is string cpu ? cpu + "% of " + (cores == null ? "all" : cores.ToString()) + " cores" : null);
        Line("Chip", S(d, "processor"));
        Used("Memory", N(d, "memory_used_bytes"), N(d, "memory_total_bytes"));
        Line("Memory pressure", S(d, "memory_pressure"));
        Used("Swap", N(d, "swap_used_bytes"), N(d, "swap_total_bytes"));
        Used("Committed", N(d, "committed_bytes"), N(d, "commit_limit_bytes"));
        if (d.TryGetProperty("disks", out var disks) && disks.ValueKind == System.Text.Json.JsonValueKind.Array)
            foreach (var x in disks.EnumerateArray())
                Used(S(x, "name") ?? "Disk", N(x, "used_bytes"), N(x, "total_bytes"));
        if (d.TryGetProperty("battery", out var b) && b.ValueKind == System.Text.Json.JsonValueKind.Object)
            Line("Battery", N(b, "percent") + "% " + S(b, "state"));
        if (
            d.TryGetProperty("sessions", out var sessions)
            && sessions.ValueKind == System.Text.Json.JsonValueKind.Array
            && sessions.GetArrayLength() > 0
        )
        {
            o.Append("\nSessions (processor: share of the whole computer)\n");
            o.Append("ID        MEMORY     PROCESSOR  PROCESSES\n");
            foreach (var x in sessions.EnumerateArray())
                o.Append((N(x, "id") + "").PadRight(10))
                    .Append(Size(N(x, "memory_bytes") ?? 0).PadRight(11))
                    .Append((D(x, "cpu_percent") is string p ? p + "%" : "-").PadRight(11))
                    .Append(N(x, "processes"))
                    .Append('\n');
        }
        return o.ToString().TrimEnd('\n');
    }

    public static int Percent(long used, long total)
    {
        return total <= 0 ? 0 : (int)Math.Round(100.0 * Math.Clamp(used, 0, total) / total, MidpointRounding.AwayFromZero);
    }
}

// The early warning: "nearly out of memory", said once per episode. An episode ends only when memory is clearly fine again,
// so a value that wavers around the limit does not repeat the notice. Chilli ends nothing by itself.
sealed class LowMemory
{
    public enum Level
    {
        Fine,
        Between,
        Low,
    }

    const double LowFree = 0.05,
        FineFree = 0.10,
        LowCommit = 0.95,
        FineCommit = 0.90;

    bool told;

    // the Mac's own pressure level: 1 normal, 2 warning, 4 critical
    public static Level Mac(long pressure)
    {
        return pressure == 4 ? Level.Low
            : pressure == 1 ? Level.Fine
            : Level.Between;
    }

    // Windows: under 5 % of the memory available, or more than 95 % of what programs may ask for in all already asked for
    public static Level Windows(long available, long total, long committed, long limit)
    {
        if (total <= 0 || limit <= 0)
            return Level.Between;
        double free = (double)available / total,
            commit = (double)committed / limit;
        return free < LowFree || commit > LowCommit ? Level.Low
            : free > FineFree && commit < FineCommit ? Level.Fine
            : Level.Between;
    }

    // true = tell the user now
    public bool Step(Level level)
    {
        if (level == Level.Fine)
            told = false;
        if (level != Level.Low || told)
            return false;
        told = true;
        return true;
    }
}
