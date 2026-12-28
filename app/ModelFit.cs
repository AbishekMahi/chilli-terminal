using System;

// Says whether a model fits into this computer's memory and how long a conversation it can hold. Estimates, on the safe side.
// No file, network or window code. Tested in tests/cs/ModelFitTests.cs.

sealed class FitResult
{
    public string Level; // "good", "tight" (shorter conversation), "no", "unknown"
    public int Context; // tokens to start with, 0 = do not start
    public long Needed; // bytes, 0 = cannot say
}

static class ModelFit
{
    const long Gigabyte = 1L << 30;
    const long LeastForSystem = 4 * Gigabyte;

    // buffers of the engine beside the model file and the conversation
    const long EngineBytes = Gigabyte;

    // before a download the header is not known
    const long LeastGuessedContextBytes = 2 * Gigabyte;

    static readonly int[] Contexts = { 65536, 49152, 32768 };

    // a short-sighted layer keeps its window for up to four conversations side by side, and one batch
    const int SlidingSlots = 4,
        BatchTokens = 2048;
    const int BytesPerValue = 2; // f16

    // Memory for a conversation of this many tokens; 0 = cannot say
    public static long ContextBytes(GgufInfo g, int context)
    {
        if (g == null || context <= 0 || g.Layers <= 0)
            return 0;
        int heads = g.HeadsKv > 0 ? g.HeadsKv : g.Heads;
        int perHead = g.Heads > 0 ? g.Embedding / g.Heads : 0;
        int key = g.KeyLength > 0 ? g.KeyLength : perHead;
        int value = g.ValueLength > 0 ? g.ValueLength : perHead;
        if (heads <= 0 || key <= 0 || value <= 0)
            return 0;

        bool[] sliding = g.SlidingByLayer?.Length == g.Layers ? g.SlidingByLayer : null;
        int[] byLayer = g.HeadsKvByLayer?.Length == g.Layers ? g.HeadsKvByLayer : null;
        if (sliding == null && byLayer == null)
            return Saturated((double)g.Layers * context * heads * ((long)key + value) * BytesPerValue);

        double slidingCells = Math.Min(context, (double)g.SlidingWindow * SlidingSlots + BatchTokens);
        int slidingKey = g.KeyLengthSliding > 0 ? g.KeyLengthSliding : key;
        int slidingValue = g.ValueLengthSliding > 0 ? g.ValueLengthSliding : value;
        double bytes = 0;
        for (int i = 0; i < g.Layers; i++)
        {
            double layerHeads = byLayer == null ? heads : Math.Max(0, byLayer[i]);
            bytes +=
                sliding != null && sliding[i]
                    ? slidingCells * layerHeads * ((long)slidingKey + slidingValue)
                    : context * layerHeads * ((long)key + value);
        }
        return Saturated(bytes * BytesPerValue);
    }

    // g is null before a download
    public static FitResult Judge(long fileBytes, GgufInfo g, long totalMemory)
    {
        if (fileBytes <= 0 || totalMemory <= 0)
            return Result("unknown", 0, 0);
        long budget = totalMemory - Math.Max(LeastForSystem, totalMemory / 4);
        int most = g?.ContextLength > 0 ? g.ContextLength : int.MaxValue;
        if (most < LocalModels.MinContext || fileBytes > budget - EngineBytes)
            return Result("no", 0, Sum(fileBytes, EngineBytes));

        if (g == null)
        {
            long needed = Sum(Sum(fileBytes, EngineBytes), Math.Max(LeastGuessedContextBytes, fileBytes / 4));
            return Result(needed <= budget ? "good" : "tight", Contexts[0], needed);
        }

        long smallest = 0;
        foreach (int wanted in Contexts)
        {
            int context = Math.Min(wanted, most);
            long conversation = ContextBytes(g, context);
            if (conversation == 0)
                return Result("unknown", Math.Min(Contexts[^1], most), fileBytes + EngineBytes);
            smallest = Sum(fileBytes + EngineBytes, conversation);
            if (smallest <= budget)
                return Result(context == Math.Min(Contexts[0], most) ? "good" : "tight", context, smallest);
        }
        return Result("no", 0, smallest);
    }

    static long Saturated(double bytes)
    {
        return bytes >= long.MaxValue ? long.MaxValue : (long)bytes;
    }

    static long Sum(long a, long b)
    {
        return a > long.MaxValue - b ? long.MaxValue : a + b;
    }

    static FitResult Result(string level, int context, long needed)
    {
        return new FitResult
        {
            Level = level,
            Context = context,
            Needed = needed,
        };
    }
}
