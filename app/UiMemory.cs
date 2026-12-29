using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

// The memory panel: what each part of Chilli uses, and giving unused memory back.
partial class MainForm
{
    const int AskUiMs = 1500;
    static readonly string[] EngineParts = { "Browser engine", "Page renderer", "Graphics (GPU)", "Engine helpers" };

    static string EnginePart(string kind)
    {
        return kind == "Browser" ? EngineParts[0]
            : kind == "Renderer" ? EngineParts[1]
            : kind == "Gpu" ? EngineParts[2]
            : EngineParts[3];
    }

    // the session host, and other processes of this install; not the window itself
    static List<int> OtherOwnPids()
    {
        var pids = new List<int>(Profile.OwnChilliPids());
        pids.Remove(Environment.ProcessId);
        return pids;
    }

    static long SumPrivate(IEnumerable<int> pids)
    {
        long sum = 0;
        foreach (int pid in pids)
            sum += MemInfo.Priv(pid);
        return sum;
    }

    // the three numbers in the status bar
    void MemSum()
    {
        try
        {
            var engine = new HashSet<int>();
            foreach (var process in WebProcs())
                engine.Add(process.Key);
            PostLater(
                new
                {
                    t = "mem",
                    host = MemInfo.Priv(Environment.ProcessId),
                    web = SumPrivate(engine),
                    dmn = SumPrivate(OtherOwnPids()),
                }
            );
        }
        catch { } // asked again in a few seconds
    }

    int detailRunning;

    void MemDetail()
    {
        if (System.Threading.Interlocked.Exchange(ref detailRunning, 1) == 1)
            return;
        try
        {
            var engine = WebProcs();
            var others = OtherOwnPids();
            var parts = new Dictionary<string, long>();
            foreach (var process in engine)
            {
                string part = EnginePart(process.Value);
                parts[part] = parts.GetValueOrDefault(part) + MemInfo.Priv(process.Key);
            }
            var rows = new List<object>();
            void Row(string label, long bytes, string about)
            {
                rows.Add(
                    new
                    {
                        l = label,
                        b = bytes,
                        d = about,
                    }
                );
            }
            Row("Window", MemInfo.Priv(Environment.ProcessId), "the Chilli window itself");
            foreach (string part in EngineParts)
                if (parts.TryGetValue(part, out long bytes))
                    Row(
                        part,
                        bytes,
                        part == EngineParts[2] ? "GPU rendering; set engine.gpu to false in config.json to save this"
                            : Os.Mac ? "WebKit"
                            : "WebView2"
                    );
            Row("Session host", SumPrivate(others), "keeps terminals alive when the window closes");

            long inUse = Environment.WorkingSet;
            foreach (var process in engine)
                inUse += WorkingSetOf(process.Key);
            foreach (int pid in others)
                inUse += WorkingSetOf(pid);
            var read = ReadSystem();
            PostLater(
                new
                {
                    t = "memdetail",
                    rows,
                    sess = SessionMemory(read.Cpu),
                    ws = inUse,
                    sys = SystemStats.Data(read.Now, false),
                }
            );
        }
        catch { }
        finally
        {
            detailRunning = 0;
        }
    }

    static long WorkingSetOf(int pid)
    {
        try
        {
            using (var process = Process.GetProcessById(pid))
                return process.WorkingSet64;
        }
        catch
        {
            return 0; // it ended
        }
    }

    // per session: everything its shell started, and the biggest program in it
    List<object> SessionMemory(Dictionary<int, double?> cpu)
    {
        var all = MemInfo.Snapshot();
        var list = new List<object>();
        foreach (var session in sessPid)
        {
            var tree = MemInfo.Tree(session.Value, all);
            long sum = 0,
                most = 0;
            int biggest = 0;
            foreach (int pid in tree)
            {
                long bytes = MemInfo.Priv(pid);
                sum += bytes;
                if (bytes > most)
                {
                    most = bytes;
                    biggest = pid;
                }
            }
            if (sum > 0)
                list.Add(
                    new
                    {
                        id = session.Key,
                        b = sum,
                        top = all.Find(p => p.Id == biggest).Name ?? "",
                        n = tree.Count,
                        c = cpu.GetValueOrDefault(session.Key),
                    }
                );
        }
        return list;
    }

    const long HeavyWork = 48L * 1024 * 1024;
    const int RoundsAfter = 4; // .NET keeps big buffers for reuse and lets go of them only when they were unused for some rounds
    long allocatedAt;
    int roundsLeft;

    // Large records leave hundreds of MB behind, and without new work .NET never cleans up. Called every half minute.
    void GiveBack()
    {
        long now = GC.GetTotalAllocatedBytes();
        if (now - allocatedAt > HeavyWork)
            roundsLeft = RoundsAfter;
        else if (roundsLeft == 0)
            return;
        roundsLeft--;
        allocatedAt = now;
        Task.Run(() => GC.Collect(2, GCCollectionMode.Aggressive, true, true));
    }

    const long HeavyReads = 8L * 1024 * 1024;
    const int ReadsRestMs = 2000;
    long readSince;

    // Text of long chats becomes garbage at once, but .NET would let hundreds of MB pile up. bytes = how much text was passed on
    void GiveBackReads(long bytes)
    {
        if (bytes <= 0)
            return;
        long before = Interlocked.Add(ref readSince, bytes) - bytes;
        if (before >= HeavyReads || before + bytes < HeavyReads)
            return; // a clean-up is on its way, or it is not worth one
        Task.Delay(ReadsRestMs)
            .ContinueWith(
                _ =>
                {
                    Interlocked.Exchange(ref readSince, 0);
                    GC.Collect(2, GCCollectionMode.Aggressive, true, true);
                },
                TaskScheduler.Default
            );
    }

    void MemTrim()
    {
        try
        {
            var pids = new List<int>(Profile.OwnChilliPids());
            foreach (var process in WebProcs())
                pids.Add(process.Key);
#if !MAC
            OnUi(() => SetEngineMemory(CoreWebView2MemoryUsageTargetLevel.Low));
#endif
            MemInfo.Trim(pids);
#if !MAC
            EngineMemoryBack();
#endif
            PostLater(new { t = "memtrimmed" });
        }
        catch { }
    }

#if !MAC
    const int TrimHoldMs = 4000;
    System.Threading.Timer memBack;

    void EngineMemoryBack()
    {
        memBack?.Dispose();
        memBack = new System.Threading.Timer(
            _ => OnUi(() => SetEngineMemory(CoreWebView2MemoryUsageTargetLevel.Normal)),
            null,
            TrimHoldMs,
            System.Threading.Timeout.Infinite
        );
    }

    // process id and kind of the browser engine's processes. Not for the window thread: it is asked from another one.
    List<KeyValuePair<int, string>> WebProcs()
    {
        var answer = new TaskCompletionSource<List<KeyValuePair<int, string>>>();
        OnUi(() =>
        {
            var list = new List<KeyValuePair<int, string>>();
            try
            {
                foreach (var process in core.Environment.GetProcessInfos())
                    list.Add(new KeyValuePair<int, string>(process.ProcessId, process.Kind.ToString()));
            }
            catch { } // the engine is not there yet, or not any more
            answer.SetResult(list);
        });
        return answer.Task.Wait(AskUiMs) ? answer.Task.Result : new List<KeyValuePair<int, string>>();
    }
#endif
}
