using System;
using System.Collections.Generic;

// Says whether a model fits into this computer's memory and how long a conversation it can hold. Estimates, on the safe side.
// No file, network or window code. Tested in tests/cs/ModelFitTests.cs.

sealed class FitResult
{
    public string Level; // "good", "tight" (shorter conversation), "no", "unknown"
    public int Context; // tokens to start with, 0 = do not start
    public long Needed; // bytes, 0 = cannot say
}

sealed class ContextChoice
{
    public int Tokens;
    public long Needed; // bytes, 0 = cannot say
    public bool Fits;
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
    static readonly int[] ChatContexts = { 8192, 16384, 32768, 65536, 131072, 262144 };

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
        long budget = Budget(totalMemory);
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

    static long Budget(long totalMemory)
    {
        return totalMemory - Math.Max(LeastForSystem, totalMemory / 4);
    }

    // Whether the model fits with a conversation of this many tokens
    public static bool Holds(long fileBytes, GgufInfo g, long totalMemory, int context)
    {
        if (g == null || context < EngineCore.MinContext || g.ContextLength > 0 && context > g.ContextLength)
            return false;
        long conversation = ContextBytes(g, context);
        if (conversation == 0)
            return context <= Contexts[^1]; // cannot say: no more than such a model gets anyway
        return Sum(fileBytes + EngineBytes, conversation) <= Budget(totalMemory);
    }

    // The sizes to choose from in the settings of the chat, small to large
    public static List<ContextChoice> Choices(long fileBytes, GgufInfo g, long totalMemory)
    {
        var list = new List<ContextChoice>();
        foreach (int size in ChatContexts)
        {
            int tokens = g.ContextLength > 0 ? Math.Min(size, g.ContextLength) : size;
            if (tokens < EngineCore.MinContext || list.Count > 0 && list[^1].Tokens == tokens)
                break;
            long conversation = ContextBytes(g, tokens);
            list.Add(
                new ContextChoice
                {
                    Tokens = tokens,
                    Needed = conversation == 0 ? 0 : Sum(fileBytes + EngineBytes, conversation),
                    Fits = Holds(fileBytes, g, totalMemory, tokens),
                }
            );
        }
        return list;
    }

    // The size the engine gets, 0 = not possible. wanted: chosen for the chat, 0 = none. now: the size it runs or ran with.
    // Running sessions were told a size at their start: less would cut their conversation without a word, and more would load the
    // model again between two of their questions. A session that starts needs the usual size, whatever the chat had chosen; more
    // than that is fine.
    public static int Context(long fileBytes, GgufInfo g, long totalMemory, int wanted, int now, bool inUse, bool forSession)
    {
        int usual = Judge(fileBytes, g, totalMemory).Context,
            most = g.ContextLength > 0 ? g.ContextLength : int.MaxValue,
            chosen = Math.Min(wanted, most);
        if (forSession || chosen <= 0 || !Holds(fileBytes, g, totalMemory, chosen))
            chosen = usual;
        if (now > 0 && (inUse || forSession && now > chosen))
        {
            if (now == usual || Holds(fileBytes, g, totalMemory, now))
                return now;
            return inUse ? 0 : chosen;
        }
        return chosen;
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
