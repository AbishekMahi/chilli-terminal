using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

// Reads what the header of a GGUF model file says (github.com/ggml-org/ggml, docs/gguf.md). The file comes from the internet,
// so every length and count is limited and nothing is trusted. No network and no window code. Tested in tests/cs/GgufTests.cs.

sealed class GgufInfo
{
    // 0 or null = the file does not say
    public string Architecture;
    public string Name;
    public int ContextLength;
    public int Layers;
    public int Embedding;
    public int Heads;
    public int HeadsKv; // the largest, when every layer has its own
    public int KeyLength;
    public int ValueLength;
    public int SlidingWindow;
    public int SplitCount;
    public bool? Tools; // null = no chat template to look at
    public bool? Thinks; // can think before it answers, as far as its template says
    public bool Recurrent; // keeps a state that cannot be rolled back, alone or beside attention

    // what makes the memory estimate of layers that only look back a short way close to the truth
    public int[] HeadsKvByLayer;
    public bool[] SlidingByLayer;
    public int KeyLengthSliding;
    public int ValueLengthSliding;
}

static class GgufFile
{
    // a large vocabulary makes a header of some tens of megabytes
    public const long MaxHeaderBytes = 128L * 1024 * 1024;
    public const int MaxKeys = 4096,
        MaxElements = 4_000_000,
        MaxKeyBytes = 65535,
        MaxStringBytes = 32 * 1024 * 1024,
        MaxTemplateBytes = 1024 * 1024,
        MaxDepth = 4,
        MaxLayers = 1024;
    const int MaxKept = 64,
        MaxTextBytes = 4096,
        MaxNameLength = 128,
        MaxArchitectureLength = 64;

    const uint TypeBool = 7,
        TypeString = 8,
        TypeArray = 9;

    const string Template = "tokenizer.chat_template";

    static readonly string[] Wanted =
    {
        ".context_length",
        ".block_count",
        ".embedding_length",
        ".attention.head_count",
        ".attention.head_count_kv",
        ".attention.key_length",
        ".attention.value_length",
        ".attention.key_length_swa",
        ".attention.value_length_swa",
        ".attention.sliding_window",
        ".attention.sliding_window_pattern",
    };

    // the architectures llama.cpp calls recurrent or hybrid (src/llama-arch.cpp)
    static readonly HashSet<string> RecurrentArchitectures = new HashSet<string>(StringComparer.Ordinal)
    {
        "mamba",
        "mamba2",
        "rwkv6",
        "rwkv6qwen2",
        "rwkv7",
        "arwkv7",
        "jamba",
        "falcon-h1",
        "plamo2",
        "granitehybrid",
        "lfm2",
        "lfm2moe",
        "lfm3",
        "quark",
        "zaya1",
        "nemotron_h",
        "nemotron_h_moe",
        "metis16",
        "qwen3next",
        "nemochonk",
        "kimi-linear",
        "bailingmoe3",
        "kimi-k3",
        "kimi-k31",
        "raon1",
        "glm5-next",
        "qwen35",
        "qwen35moe",
        "clover_moe",
        "qwen4exp",
        "deepseek4",
        "deepseek41",
        "minimax-01",
        "zonos3",
        "inkling2",
        "inkling2_loop",
    };

    sealed class Unusable : Exception { }

    // null = not a GGUF file we can use
    public static GgufInfo Read(Stream s)
    {
        if (s == null)
            return null;
        try
        {
            return Header(new Reader(s));
        }
        catch (Exception e) when (e is Unusable || e is IOException)
        {
            return null;
        }
    }

    static GgufInfo Header(Reader r)
    {
        if (r.U32() != 0x46554747) // "GGUF"
            return null;
        // version 1 counted differently; a big-endian file reads here as a huge number
        uint version = r.U32();
        if (version != 2 && version != 3)
            return null;
        r.U64(); // tensor count
        ulong keys = r.U64();
        if (keys > MaxKeys)
            return null;

        var numbers = new Dictionary<string, long[]>(StringComparer.Ordinal);
        string architecture = null,
            name = null,
            type = null;
        bool? tools = null,
            thinks = null;
        long split = 0;

        for (ulong i = 0; i < keys; i++)
        {
            string key = r.Text(MaxKeyBytes) ?? throw new Unusable();
            uint kind = r.U32();
            if (kind == TypeString && key == "general.architecture")
                architecture = r.Text(MaxTextBytes);
            else if (kind == TypeString && key == "general.name")
                name = r.Text(MaxTextBytes);
            else if (kind == TypeString && key == "general.type")
                type = r.Text(MaxTextBytes);
            else if (kind == TypeString && (key == Template || key.StartsWith(Template + ".", StringComparison.Ordinal)))
            {
                string template = r.Text(MaxTemplateBytes);
                if (template != null && tools != true)
                    tools = template.Contains("tools", StringComparison.Ordinal);
                if (template != null && thinks != true)
                    thinks =
                        template.Contains("enable_thinking", StringComparison.Ordinal)
                        || template.Contains("<think>", StringComparison.Ordinal);
            }
            else if (key == "split.count")
                split = Number(r, kind) ?? 0;
            else if (numbers.Count < MaxKept && Wanted.Any(w => key.EndsWith(w, StringComparison.Ordinal)))
                Keep(r, kind, key, numbers);
            else
                Skip(r, kind, 0);
        }

        if (!IsArchitecture(architecture) || type != null && type != "model")
            return null;
        // the picture and sound part of a model, not a model
        if (architecture == "clip")
            return null;

        long[] All(string suffix) => numbers.TryGetValue(architecture + suffix, out var v) ? v : Array.Empty<long>();
        int Largest(string suffix) => All(suffix).Select(Small).DefaultIfEmpty(0).Max();

        var info = new GgufInfo
        {
            Architecture = architecture,
            Name = string.IsNullOrEmpty(name) ? null : TextClean.Clean(name, MaxNameLength),
            ContextLength = Largest(".context_length"),
            Layers = Largest(".block_count"),
            Embedding = Largest(".embedding_length"),
            Heads = Largest(".attention.head_count"),
            HeadsKv = Largest(".attention.head_count_kv"),
            KeyLength = Largest(".attention.key_length"),
            ValueLength = Largest(".attention.value_length"),
            KeyLengthSliding = Largest(".attention.key_length_swa"),
            ValueLengthSliding = Largest(".attention.value_length_swa"),
            SlidingWindow = Largest(".attention.sliding_window"),
            SplitCount = Small(split),
            Tools = tools,
            Thinks = thinks,
            Recurrent = RecurrentArchitectures.Contains(architecture),
        };
        var heads = All(".attention.head_count_kv");
        if (info.Layers > 0 && info.Layers <= MaxLayers && heads.Length == info.Layers)
            info.HeadsKvByLayer = heads.Select(Small).ToArray();
        info.SlidingByLayer = Sliding(info, All(".attention.sliding_window_pattern"));
        return info;
    }

    // Which layers only look back SlidingWindow tokens. Without a pattern in the file llama.cpp has one per architecture
    // (src/models); for any other architecture the answer is "not known" and every layer counts in full.
    static bool[] Sliding(GgufInfo g, long[] pattern)
    {
        if (g.SlidingWindow <= 0 || g.Layers <= 0 || g.Layers > MaxLayers)
            return null;
        if (pattern.Length == g.Layers)
            return pattern.Select(x => x != 0).ToArray();
        long every =
            pattern.Length == 1 ? pattern[0]
            : pattern.Length > 1 ? 0
            : g.Architecture switch
            {
                "gemma2" or "gpt-oss" => 2,
                "gemma3n" => 5,
                "gemma3" => 6,
                _ => 0,
            };
        if (every < 2)
            return null;
        return Enumerable.Range(0, g.Layers).Select(i => i % every < every - 1).ToArray();
    }

    static bool IsArchitecture(string a)
    {
        return !string.IsNullOrEmpty(a)
            && a.Length <= MaxArchitectureLength
            && a.All(c => c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '-' || c == '_');
    }

    // a number that is negative or too large for any model counts as not said
    static int Small(long n)
    {
        return n > 0 && n <= int.MaxValue ? (int)n : 0;
    }

    static int Size(uint kind)
    {
        return kind switch
        {
            0 or 1 or TypeBool => 1,
            2 or 3 => 2,
            4 or 5 or 6 => 4,
            10 or 11 or 12 => 8,
            _ => 0,
        };
    }

    // a whole number or a truth value; null for a fraction, which is read and ignored
    static long? Number(Reader r, uint kind)
    {
        switch (kind)
        {
            case 0:
                return r.Byte();
            case 1:
                return (sbyte)r.Byte();
            case 2:
                return (ushort)r.Unsigned(2);
            case 3:
                return (short)r.Unsigned(2);
            case 4:
                return r.U32();
            case 5:
                return (int)r.U32();
            case TypeBool:
                byte b = r.Byte();
                return b <= 1 ? b : throw new Unusable();
            case 10:
                return (long)Math.Min(r.U64(), long.MaxValue);
            case 11:
                return (long)r.U64();
            default:
                Skip(r, kind, 0);
                return null;
        }
    }

    static void Keep(Reader r, uint kind, string key, Dictionary<string, long[]> numbers)
    {
        if (kind != TypeArray)
        {
            if (Number(r, kind) is long one)
                numbers[key] = new[] { one };
            return;
        }
        uint item = r.U32();
        ulong count = r.U64();
        if (count > MaxElements)
            throw new Unusable();
        if (count > MaxLayers || item == TypeArray || item == TypeString)
        {
            SkipItems(r, item, count, 1);
            return;
        }
        var list = new List<long>();
        for (ulong i = 0; i < count; i++)
            if (Number(r, item) is long n)
                list.Add(n);
        numbers[key] = list.ToArray();
    }

    static void Skip(Reader r, uint kind, int depth)
    {
        if (kind == TypeString)
            r.SkipText();
        else if (kind == TypeArray)
        {
            if (depth >= MaxDepth)
                throw new Unusable();
            uint item = r.U32();
            ulong count = r.U64();
            if (count > MaxElements)
                throw new Unusable();
            SkipItems(r, item, count, depth + 1);
        }
        else
            r.Skip(Size(kind) > 0 ? Size(kind) : throw new Unusable());
    }

    static void SkipItems(Reader r, uint item, ulong count, int depth)
    {
        int size = Size(item);
        if (size > 0)
            r.Skip((long)count * size);
        else
            for (ulong i = 0; i < count; i++)
                Skip(r, item, depth);
    }

    // reads forwards only, so that any stream works, and stops at MaxHeaderBytes
    sealed class Reader
    {
        readonly Stream stream;
        readonly byte[] buffer = new byte[64 * 1024];
        int at,
            end;
        long taken;

        public Reader(Stream s)
        {
            stream = s;
        }

        public byte Byte()
        {
            if (at == end)
                Fill();
            if (++taken > MaxHeaderBytes)
                throw new Unusable();
            return buffer[at++];
        }

        void Fill()
        {
            at = 0;
            end = stream.Read(buffer, 0, buffer.Length);
            if (end <= 0)
                throw new Unusable(); // cut off
        }

        // little-endian
        public ulong Unsigned(int bytes)
        {
            ulong n = 0;
            for (int i = 0; i < bytes; i++)
                n |= (ulong)Byte() << (8 * i);
            return n;
        }

        public uint U32() => (uint)Unsigned(4);

        public ulong U64() => Unsigned(8);

        // into == null: the bytes are passed over
        void Take(long count, MemoryStream into)
        {
            if (count < 0 || count > MaxHeaderBytes - taken)
                throw new Unusable();
            taken += count;
            while (count > 0)
            {
                if (at == end)
                    Fill();
                int part = (int)Math.Min(count, end - at);
                into?.Write(buffer, at, part);
                at += part;
                count -= part;
            }
        }

        public void Skip(long count) => Take(count, null);

        int TextLength()
        {
            ulong n = U64();
            return n <= MaxStringBytes ? (int)n : throw new Unusable();
        }

        public void SkipText() => Skip(TextLength());

        // null = longer than max, passed over. The memory grows with what is there, not with what the file claims.
        public string Text(int max)
        {
            int length = TextLength();
            if (length > max)
            {
                Skip(length);
                return null;
            }
            var into = new MemoryStream();
            Take(length, into);
            return Encoding.UTF8.GetString(into.GetBuffer(), 0, (int)into.Length);
        }
    }
}
