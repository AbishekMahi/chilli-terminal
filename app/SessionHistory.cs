using System;
using System.Text;

// The last output of one session, kept as UTF-8. It is replayed when a window attaches, and read by chilli-cli.
// Not safe for several threads: the session's own lock guards it. Lengths are counted in characters (UTF-16 units), because
// that is what output is counted in everywhere else.
sealed class SessionHistory
{
    public const int MaxChars = 600000, // when it is longer than this ...
        KeepChars = 450000; // ... the oldest part goes, down to this
    const int BorderChars = 2000, // so far a better place to start is looked for
        GrowBytes = 64 * 1024;
    const byte Escape = 0x1B;

    byte[] bytes = Array.Empty<byte>();
    int used;

    public int Chars { get; private set; }

    public void Append(ReadOnlySpan<byte> utf8, int chars)
    {
        if (used + utf8.Length > bytes.Length)
            Array.Resize(ref bytes, used + utf8.Length + GrowBytes);
        utf8.CopyTo(bytes.AsSpan(used));
        used += utf8.Length;
        Chars += chars;
        if (Chars > MaxChars)
            Trim();
    }

    // Starts again after a line break, else at an escape sequence, else at a whole character.
    void Trim()
    {
        int removed = 0,
            cut = Skip(0, Chars - KeepChars, ref removed);
        int extra = 0,
            windowEnd = Skip(cut, BorderChars, ref extra);
        var window = bytes.AsSpan(cut, windowEnd - cut);
        int border = window.IndexOf((byte)'\n') + 1;
        if (border == 0)
            border = Math.Max(0, window.IndexOf(Escape));
        removed += Encoding.UTF8.GetCharCount(window.Slice(0, border));
        cut += border;
        used -= cut;
        Chars -= removed;
        Buffer.BlockCopy(bytes, cut, bytes, 0, used);
    }

    // from a place in the bytes over "count" characters, to the start of the next one; adds what was passed to "passed"
    int Skip(int from, int count, ref int passed)
    {
        int at = from,
            done = 0;
        while (at < used && done < count)
        {
            byte lead = bytes[at];
            int size =
                lead < 0x80 ? 1
                : lead < 0xE0 ? 2
                : lead < 0xF0 ? 3
                : 4;
            at += size;
            done += size == 4 ? 2 : 1;
        }
        passed += done;
        return Math.Min(at, used);
    }

    public byte[] Copy()
    {
        return bytes.AsSpan(0, used).ToArray();
    }

    public string Text()
    {
        return Encoding.UTF8.GetString(bytes, 0, used);
    }

    // the length of the next piece of "all" from "from": at most max bytes, and never inside a character
    public static int PieceLength(ReadOnlySpan<byte> all, int from, int max)
    {
        if (all.Length - from <= max)
            return all.Length - from;
        int end = from + max;
        while (end > from + 1 && (all[end] & 0xC0) == 0x80)
            end--;
        return end - from;
    }
}
