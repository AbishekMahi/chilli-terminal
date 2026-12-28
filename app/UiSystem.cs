using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;

// "This computer" in the window: the readings for the memory panel and for chilli-cli system, the processor use of each
// session, and the early warning. Everything here runs off the window thread, and only when somebody asks.
partial class MainForm
{
    const int StaleSeconds = 10,
        TooSoonMs = 500,
        FirstGapMs = 400;

    volatile bool uiSystem; // the switch "Let an agent see system usage"
    readonly object systemGate = new object();
    readonly LowMemory lowMemory = new LowMemory();
    Sample lastSample;

    sealed class Sample
    {
        public DateTime At;
        public (long Busy, long Total)? Cpu;
        public Dictionary<int, ProcTime> Procs = new Dictionary<int, ProcTime>();
        public Dictionary<int, List<int>> Trees = new Dictionary<int, List<int>>(); // by session
    }

    // the programs of every local session; a tab of another machine has no process here and is left out anyway
    Dictionary<int, List<int>> SessionTrees()
    {
        var all = MemInfo.Snapshot();
        var trees = new Dictionary<int, List<int>>();
        foreach (var session in sessPid)
            if (!MachineIds.Is(session.Key))
                trees[session.Key] = MemInfo.Tree(session.Value, all);
        return trees;
    }

    static Sample TakeSample(Dictionary<int, List<int>> trees)
    {
        var s = new Sample
        {
            At = DateTime.UtcNow,
            Cpu = SystemReader.CpuTicks(),
            Trees = trees,
        };
        foreach (var tree in trees.Values)
        foreach (int pid in tree)
            if (SystemReader.Time(pid) is ProcTime time)
                s.Procs[pid] = time;
        return s;
    }

    // The computer's numbers and the processor use per session, both since the reading before. The first time, or after a
    // pause, two readings are taken a moment apart.
    (SystemNow Now, Dictionary<int, double?> Cpu, Dictionary<int, List<int>> Trees) ReadSystem()
    {
        lock (systemGate)
        {
            var before = lastSample;
            var age = before == null ? TimeSpan.MaxValue : DateTime.UtcNow - before.At;
            if (age > TimeSpan.FromSeconds(StaleSeconds) || age < TimeSpan.FromMilliseconds(TooSoonMs))
            {
                before = TakeSample(SessionTrees());
                Thread.Sleep(FirstGapMs);
            }
            var now = lastSample = TakeSample(SessionTrees());
            var cpu = new Dictionary<int, double?>();
            foreach (var tree in now.Trees)
                cpu[tree.Key] = SystemStats.SessionCpu(tree.Value, before.Procs, now.Procs, before.At, now.At, Environment.ProcessorCount);
            return (SystemReader.Now(before.Cpu, now.Cpu), cpu, now.Trees);
        }
    }

    // What an agent gets: numbers and session numbers, no title, folder or name that anybody typed.
    string SystemForAgent()
    {
        var read = ReadSystem();
        var data = SystemStats.Data(read.Now, true);
        data["sessions"] = read
            .Trees.OrderBy(t => t.Key)
            .Select(t => new
            {
                id = t.Key,
                memory_bytes = t.Value.Sum(MemInfo.Priv),
                cpu_percent = read.Cpu.GetValueOrDefault(t.Key),
                processes = t.Value.Count,
            })
            .ToList();
        return UiAgentCore.Ok(data);
    }

    // Asked by the page at the slow pace of the memory chip, only while the window is visible and the warning is on.
    void WatchMemory()
    {
        try
        {
            bool tell;
            lock (lowMemory)
                tell = lowMemory.Step(SystemReader.MemoryLevel());
            if (!tell)
                return;
            int most = 0;
            long bytes = 0;
            foreach (var tree in SessionTrees())
            {
                long sum = tree.Value.Sum(MemInfo.Priv);
                if (sum > bytes)
                    (most, bytes) = (tree.Key, sum);
            }
            PostLater(
                new
                {
                    t = "lowmem",
                    id = most,
                    b = bytes,
                }
            );
        }
        catch { } // the next call looks again
    }
}
