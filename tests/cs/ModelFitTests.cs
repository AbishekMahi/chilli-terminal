using System;

// Does a model fit into memory: app/ModelFit.cs
static class ModelFitTests
{
    const long GB = 1L << 30;

    // 20 layers take 2.5 GiB at 65536 tokens
    static GgufInfo Model(int context = 131072, int layers = 20) =>
        new GgufInfo
        {
            Architecture = "llama",
            ContextLength = context,
            Layers = layers,
            Embedding = 4096,
            Heads = 32,
            HeadsKv = 4,
            KeyLength = 128,
            ValueLength = 128,
        };

    static bool Is(FitResult f, string level, int context) => f.Level == level && f.Context == context;

    public static void Run(Action<string, Func<bool>> T)
    {
        T("fit: context memory at f16", () => ModelFit.ContextBytes(Model(), 65536) == 20L * 65536 * 4 * 256 * 2);
        T(
            "fit: lengths and heads not said come from the whole size",
            () =>
            {
                var g = new GgufInfo
                {
                    Layers = 2,
                    Embedding = 640,
                    Heads = 10,
                };
                return ModelFit.ContextBytes(g, 1000) == 2L * 1000 * 10 * 128 * 2;
            }
        );
        T(
            "fit: each layer with its own heads and short look back",
            () =>
            {
                var g = Model(layers: 2);
                g.HeadsKvByLayer = new[] { 4, 1 };
                g.SlidingByLayer = new[] { true, false };
                g.SlidingWindow = 512;
                g.KeyLengthSliding = g.ValueLengthSliding = 64;
                return ModelFit.ContextBytes(g, 65536) == (4096L * 4 * 128 + 65536L * 1 * 256) * 2;
            }
        );
        T(
            "fit: cannot say without layers or heads",
            () =>
                ModelFit.ContextBytes(null, 65536) == 0
                && ModelFit.ContextBytes(Model(layers: 0), 65536) == 0
                && ModelFit.ContextBytes(new GgufInfo { Layers = 9 }, 65536) == 0
                && ModelFit.ContextBytes(Model(), 0) == 0
        );
        T(
            "fit: hostile sizes do not wrap around",
            () =>
            {
                int m = int.MaxValue;
                var g = new GgufInfo
                {
                    Layers = m,
                    HeadsKv = m,
                    KeyLength = m,
                    ValueLength = m,
                };
                var f = ModelFit.Judge(long.MaxValue, g, long.MaxValue);
                return ModelFit.ContextBytes(g, m) == long.MaxValue
                    && ModelFit.Judge(GB, g, 64 * GB).Level == "no"
                    && f.Level == "no"
                    && f.Needed > 0;
            }
        );
        T("fit: good with the longest conversation", () => Is(ModelFit.Judge(5 * GB, Model(), 16 * GB), "good", 65536));
        // 12 GiB are free: 1 for the engine, 2.5, 1.9 or 1.25 for the conversation
        T(
            "fit: a shorter conversation when it is tight",
            () =>
                Is(ModelFit.Judge(9 * GB, Model(), 16 * GB), "tight", 49152)
                && Is(ModelFit.Judge(9 * GB + GB / 2, Model(), 16 * GB), "tight", 32768)
        );
        T("fit: no when even the shortest does not fit", () => Is(ModelFit.Judge(10 * GB, Model(), 16 * GB), "no", 0));
        T(
            "fit: the system keeps 4 GB or a quarter",
            () =>
                ModelFit.Judge(4 * GB, null, 8 * GB).Level == "no"
                && ModelFit.Judge(48 * GB, null, 64 * GB).Level == "no"
                && ModelFit.Judge(40 * GB, null, 64 * GB).Level == "tight"
        );
        T(
            "fit: never above the model's own length",
            () =>
                Is(ModelFit.Judge(GB, Model(40960), 16 * GB), "good", 40960) && Is(ModelFit.Judge(GB, Model(25000), 16 * GB), "good", 25000)
        );
        T("fit: a model below 25000 tokens is refused", () => Is(ModelFit.Judge(GB, Model(24999), 64 * GB), "no", 0));
        T(
            "fit: before a download",
            () =>
                Is(ModelFit.Judge(5 * GB, null, 16 * GB), "good", 65536)
                && Is(ModelFit.Judge(10 * GB, null, 16 * GB), "tight", 65536)
                && Is(ModelFit.Judge(12 * GB, null, 16 * GB), "no", 0)
        );
        T(
            "fit: a header that does not say enough",
            () =>
                Is(ModelFit.Judge(GB, new GgufInfo(), 16 * GB), "unknown", 32768)
                && Is(ModelFit.Judge(20 * GB, new GgufInfo(), 16 * GB), "no", 0)
        );
        T(
            "fit: unknown size or memory",
            () =>
                Is(ModelFit.Judge(0, Model(), 16 * GB), "unknown", 0)
                && Is(ModelFit.Judge(GB, Model(), 0), "unknown", 0)
                && Is(ModelFit.Judge(-1, null, -1), "unknown", 0)
        );
    }
}
