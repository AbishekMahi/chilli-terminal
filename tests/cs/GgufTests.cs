using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

// The GGUF header reader: app/GgufFile.cs. Every file here is built in memory.
static class GgufTests
{
    const uint U8 = 0,
        U16 = 2,
        U32 = 4,
        F32 = 6,
        Bool = 7,
        Str = 8,
        Arr = 9,
        U64 = 10;

    // Writes a header the way docs/gguf.md of ggml describes it
    sealed class Gguf
    {
        readonly MemoryStream body = new MemoryStream();
        readonly BinaryWriter w;
        ulong count;

        public Gguf()
        {
            w = new BinaryWriter(body);
        }

        public Gguf Key(string key, uint type)
        {
            count++;
            return Text(key).U(type);
        }

        public Gguf U(uint n)
        {
            w.Write(n);
            return this;
        }

        public Gguf L(ulong n)
        {
            w.Write(n);
            return this;
        }

        public Gguf B(params byte[] bytes)
        {
            w.Write(bytes);
            return this;
        }

        public Gguf Text(string s)
        {
            var bytes = Encoding.UTF8.GetBytes(s);
            return L((ulong)bytes.Length).B(bytes);
        }

        public Gguf Say(string key, string value) => Key(key, Str).Text(value);

        public Gguf Number(string key, uint value) => Key(key, U32).U(value);

        public Gguf Numbers(string key, params uint[] values)
        {
            Key(key, Arr).U(U32).L((ulong)values.Length);
            foreach (var v in values)
                U(v);
            return this;
        }

        public byte[] Bytes(uint version = 3, ulong? keys = null, string magic = "GGUF")
        {
            var all = new MemoryStream();
            var head = new BinaryWriter(all);
            head.Write(Encoding.ASCII.GetBytes(magic));
            head.Write(version);
            head.Write(1UL);
            head.Write(keys ?? count);
            head.Write(body.ToArray());
            return all.ToArray();
        }
    }

    // a whole small file for the tests of other parts
    public static byte[] File(string architecture, uint split = 0)
    {
        var g = new Gguf().Say("general.architecture", architecture);
        return (split > 0 ? g.Key("split.count", 2).B((byte)split, 0) : g).Bytes();
    }

    static Gguf Small() => new Gguf().Say("general.architecture", "llama");

    static GgufInfo Read(byte[] bytes) => GgufFile.Read(new MemoryStream(bytes));

    static GgufInfo Read(Gguf g) => Read(g.Bytes());

    // gives one byte at a time and cannot seek
    sealed class Trickle : MemoryStream
    {
        public Trickle(byte[] bytes)
            : base(bytes) { }

        public override bool CanSeek => false;

        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, 1));
    }

    sealed class Broken : MemoryStream
    {
        public override int Read(byte[] buffer, int offset, int count) => throw new IOException("disk");
    }

    static Gguf Full() =>
        Small()
            .Say("general.name", "Tiny\u202e model\n")
            .Say("general.type", "model")
            .Key("tokenizer.ggml.tokens", Arr)
            .U(Str)
            .L(3)
            .Text("a")
            .Text("bb")
            .Text("")
            .Key("tokenizer.ggml.scores", Arr)
            .U(F32)
            .L(2)
            .U(0)
            .U(0)
            .Key("llama.context_length", U64)
            .L(131072)
            .Number("llama.block_count", 4)
            .Number("llama.embedding_length", 4096)
            .Number("llama.attention.head_count", 32)
            .Numbers("llama.attention.head_count_kv", 8, 1, 8, 2)
            .Number("llama.attention.key_length", 128)
            .Number("llama.attention.value_length", 96)
            .Number("llama.attention.sliding_window", 512)
            .Key("split.count", U16)
            .B(3, 0)
            .Say("tokenizer.chat_template", "{% if tools %}{% endif %}")
            .Key("a.flag", Bool)
            .B(1)
            .Key("a.byte", U8)
            .B(9);

    public static void Run(Action<string, Func<bool>> T)
    {
        T(
            "gguf: reads everything it says",
            () =>
            {
                var g = Read(Full());
                return g.Architecture == "llama"
                    && g.Name == "Tiny model "
                    && g.ContextLength == 131072
                    && g.Layers == 4
                    && g.Embedding == 4096
                    && g.Heads == 32
                    && g.HeadsKv == 8
                    && g.HeadsKvByLayer.SequenceEqual(new[] { 8, 1, 8, 2 })
                    && g.KeyLength == 128
                    && g.ValueLength == 96
                    && g.SlidingWindow == 512
                    && g.SlidingByLayer == null
                    && g.SplitCount == 3
                    && g.Tools == true
                    && !g.Recurrent;
            }
        );
        T("gguf: a stream that gives one byte at a time", () => GgufFile.Read(new Trickle(Full().Bytes()))?.ContextLength == 131072);
        T(
            "gguf: what is not said is 0 or null",
            () =>
            {
                var g = Read(Small());
                return g.Name == null && g.ContextLength == 0 && g.HeadsKv == 0 && g.HeadsKvByLayer == null && g.Tools == null;
            }
        );
        T("gguf: version 2 is read", () => Read(Small().Bytes(version: 2)) != null);
        T("gguf: a template without tools", () => Read(Small().Say("tokenizer.chat_template", "{{ messages }}")).Tools == false);
        T(
            "gguf: tools in a second template",
            () => Read(Small().Say("tokenizer.chat_template", "x").Say("tokenizer.chat_template.tool_use", "tools")).Tools == true
        );
        T(
            "gguf: a template too long to look at",
            () => Read(Small().Say("tokenizer.chat_template", "tools" + new string(' ', GgufFile.MaxTemplateBytes))).Tools == null
        );
        T(
            "gguf: keys before the architecture count, other architectures' do not",
            () =>
            {
                var g = Read(
                    new Gguf().Number("llama.block_count", 7).Number("other.context_length", 9).Say("general.architecture", "llama")
                );
                return g.Layers == 7 && g.ContextLength == 0;
            }
        );
        T(
            "gguf: the pattern of the file says which layers slide",
            () =>
            {
                var g = Read(
                    Small()
                        .Number("llama.block_count", 3)
                        .Number("llama.attention.sliding_window", 64)
                        .Key("llama.attention.sliding_window_pattern", Arr)
                        .U(Bool)
                        .L(3)
                        .B(1, 0, 1)
                );
                return g.SlidingByLayer.SequenceEqual(new[] { true, false, true });
            }
        );
        T(
            "gguf: without one the architecture's own pattern",
            () =>
            {
                var g = Read(
                    new Gguf()
                        .Say("general.architecture", "gpt-oss")
                        .Number("gpt-oss.block_count", 4)
                        .Number("gpt-oss.attention.sliding_window", 128)
                );
                return g.SlidingByLayer.SequenceEqual(new[] { true, false, true, false });
            }
        );
        T(
            "gguf: recurrent and hybrid architectures are marked",
            () =>
                Read(new Gguf().Say("general.architecture", "mamba")).Recurrent
                && Read(new Gguf().Say("general.architecture", "granitehybrid")).Recurrent
        );
        T(
            "gguf: a negative or huge number counts as not said",
            () =>
            {
                var g = Read(Small().Key("llama.context_length", 5).U(uint.MaxValue).Key("llama.block_count", U64).L(ulong.MaxValue));
                return g.ContextLength == 0 && g.Layers == 0;
            }
        );
        T(
            "gguf: a number written as a fraction or text is ignored",
            () =>
            {
                var g = Read(Small().Key("llama.context_length", F32).U(1).Say("llama.block_count", "9"));
                return g.ContextLength == 0 && g.Layers == 0;
            }
        );

        // refusals
        T("gguf refuses: no stream", () => GgufFile.Read(null) == null);
        T("gguf refuses: an empty file", () => Read(Array.Empty<byte>()) == null);
        T("gguf refuses: another kind of file", () => Read(Small().Bytes(magic: "GGML")) == null);
        T(
            "gguf refuses: version 1, 4 and big-endian",
            () => new[] { 1u, 4u, 0x03000000u }.All(v => Read(Small().Bytes(version: v)) == null)
        );
        T(
            "gguf refuses: cut off anywhere",
            () =>
            {
                var all = Full().Bytes();
                return Enumerable.Range(0, all.Length).All(n => Read(all.Take(n).ToArray()) == null);
            }
        );
        T("gguf refuses: no architecture", () => Read(new Gguf().Say("general.name", "x")) == null);
        T(
            "gguf refuses: an architecture that is no plain word",
            () => new[] { "", "Llama", "../x", new string('a', 65) }.All(a => Read(new Gguf().Say("general.architecture", a)) == null)
        );
        T(
            "gguf refuses: picture parts and adapters",
            () =>
                Read(new Gguf().Say("general.architecture", "clip")) == null
                && Read(Small().Say("general.type", "adapter")) == null
                && Read(Small().Say("general.type", "mmproj")) == null
        );
        T(
            "gguf refuses: too many keys claimed",
            () => Read(Small().Bytes(keys: GgufFile.MaxKeys + 1)) == null && Read(Small().Bytes(keys: ulong.MaxValue)) == null
        );
        T(
            "gguf refuses: a text longer than the limit",
            () =>
                Read(Small().Key("a.b", Str).L(GgufFile.MaxStringBytes + 1UL)) == null
                && Read(Small().Key("a.b", Str).L(ulong.MaxValue)) == null
                && Read(new Gguf().Key("general.name", Str).L(ulong.MaxValue)) == null
        );
        T("gguf refuses: a key longer than the limit", () => Read(Small().Say(new string('k', GgufFile.MaxKeyBytes + 1), "x")) == null);
        T(
            "gguf refuses: a list longer than the limit",
            () =>
                Read(Small().Key("a.b", Arr).U(U8).L(GgufFile.MaxElements + 1UL)) == null
                && Read(Small().Key("a.b", Arr).U(Str).L(ulong.MaxValue)) == null
                && Read(Small().Key("llama.attention.head_count_kv", Arr).U(U32).L(ulong.MaxValue)) == null
        );
        T(
            "gguf refuses: lists nested too deep",
            () =>
            {
                var g = Small().Key("a.b", Arr);
                for (int i = 0; i < GgufFile.MaxDepth + 1; i++)
                    g.U(Arr).L(1);
                return Read(g.U(U8).L(0)) == null;
            }
        );
        T(
            "gguf refuses: an unknown type",
            () => Read(Small().Key("a.b", 13).U(0)) == null && Read(Small().Key("a.b", Arr).U(99).L(1).U(0)) == null
        );
        T("gguf refuses: a truth value that is neither 0 nor 1", () => Read(Small().Key("llama.block_count", Bool).B(2)) == null);
        T(
            "gguf refuses: a header longer than the limit",
            () =>
            {
                var g = Small();
                var text = new string('x', GgufFile.MaxStringBytes);
                for (int i = 0; i <= GgufFile.MaxHeaderBytes / GgufFile.MaxStringBytes; i++)
                    g.Say("a.b" + i, text);
                return Read(g) == null;
            }
        );
        T(
            "gguf refuses: a claimed length takes no memory",
            () =>
            {
                var bytes = new Gguf().Key("general.architecture", Str).L(4096).Bytes();
                var template = new Gguf().Key("tokenizer.chat_template", Str).L(GgufFile.MaxTemplateBytes).Bytes();
                long before = GC.GetAllocatedBytesForCurrentThread();
                bool refused = Read(bytes) == null && Read(template) == null;
                return refused && GC.GetAllocatedBytesForCurrentThread() - before < 512 * 1024;
            }
        );
        T("gguf refuses: a disk that fails", () => GgufFile.Read(new Broken()) == null);
        T(
            "gguf: damaged bytes never throw",
            () =>
            {
                var random = new Random(7);
                var all = Full().Bytes();
                for (int i = 0; i < 3000; i++)
                {
                    var copy = (byte[])all.Clone();
                    for (int n = 0; n < 1 + i % 4; n++)
                        copy[random.Next(8, copy.Length)] = (byte)random.Next(256);
                    Read(copy);
                }
                return true;
            }
        );
    }
}
