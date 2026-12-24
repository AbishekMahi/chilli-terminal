using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

// The session host: the history of a session (app\SessionHistory.cs) and the frames on its pipe (app\Frames.cs).
static class HostTests
{
    // one to four bytes in UTF-8, colours, line breaks
    static readonly string[] Pieces = { "a", "é", "日", "😀", "\u001b[31m", "\n", "text ", "\r\n", "நன்றி" };

    static void Add(SessionHistory history, string text)
    {
        history.Append(Encoding.UTF8.GetBytes(text), text.Length);
    }

    // what the history must be, worked out on text: the last characters, from a line break, else from an escape sequence
    static string Trimmed(string all)
    {
        string tail = all.Substring(all.Length - SessionHistory.KeepChars);
        if (char.IsLowSurrogate(tail[0]))
            tail = tail.Substring(1);
        string start = tail.Substring(0, 2000);
        int border = start.IndexOf('\n') + 1;
        return tail.Substring(border > 0 ? border : Math.Max(0, start.IndexOf('\u001b')));
    }

    static bool SameAsText(int seed, bool lines)
    {
        var random = new Random(seed);
        var history = new SessionHistory();
        string want = "";
        for (int i = 0; i < 160; i++)
        {
            var sb = new StringBuilder();
            for (int k = random.Next(1, 9000); k > 0; k--)
            {
                string piece = Pieces[random.Next(Pieces.Length)];
                if (lines || !piece.Contains('\n') && piece[0] != '\u001b')
                    sb.Append(piece);
            }
            string text = sb.ToString();
            Add(history, text);
            want += text;
            if (want.Length > SessionHistory.MaxChars)
                want = Trimmed(want);
            if (history.Chars != want.Length)
                return false;
        }
        return history.Text() == want && Encoding.UTF8.GetString(history.Copy()) == want;
    }

    // the pieces of a replay must each be whole text, and together the history
    static bool Replays(string text, int max)
    {
        var all = Encoding.UTF8.GetBytes(text);
        var strict = new UTF8Encoding(false, true);
        var back = new StringBuilder();
        for (int at = 0; at < all.Length; )
        {
            int length = SessionHistory.PieceLength(all, at, max);
            if (length < 1 || length > max)
                return false;
            back.Append(strict.GetString(all, at, length));
            at += length;
        }
        return back.ToString() == text;
    }

    static bool FrameSurvives(byte type, int id, byte[] payload)
    {
        var stream = new MemoryStream();
        Frames.Write(stream, new object(), type, id, payload);
        // the format: type, id, length, all little endian
        var raw = stream.ToArray();
        if (raw.Length != 9 + payload.Length || raw[0] != type || BitConverter.ToInt32(raw, 1) != id)
            return false;
        if (BitConverter.ToInt32(raw, 5) != payload.Length)
            return false;
        stream.Position = 0;
        return Frames.Read(stream, out byte t, out int i, out byte[] p) && t == type && i == id && p.AsSpan().SequenceEqual(payload);
    }

    static bool Refused(params byte[] raw)
    {
        return !Frames.Read(new MemoryStream(raw), out _, out _, out _);
    }

    public static void Run(Action<string, Func<bool>> T)
    {
        for (int seed = 1; seed <= 3; seed++)
        {
            int s = seed;
            T("history: same as text, cut at line breaks, " + s, () => SameAsText(s, true));
            T("history: same as text, cut inside characters, " + s, () => SameAsText(s, false));
        }
        T(
            "history: without a line break it starts at an escape sequence",
            () =>
            {
                var history = new SessionHistory();
                string row = "\u001b[1;1H" + new string('日', 500);
                for (int i = 0; i < 1300; i++)
                    Add(history, row);
                return history.Chars <= SessionHistory.MaxChars && history.Text().StartsWith("\u001b[1;1H", StringComparison.Ordinal);
            }
        );
        T(
            "history: a character of four bytes is never cut in half",
            () =>
            {
                foreach (int before in new[] { 0, 1 })
                {
                    var history = new SessionHistory();
                    Add(history, new string('x', before));
                    var many = new StringBuilder();
                    for (int i = 0; i < 300001; i++)
                        many.Append("😀");
                    Add(history, many.ToString());
                    string text = history.Text();
                    if (text.Contains('\uFFFD') || !text.StartsWith("😀", StringComparison.Ordinal) || text.Length != history.Chars)
                        return false;
                }
                return true;
            }
        );
        T("history: empty", () => new SessionHistory().Text() == "" && new SessionHistory().Copy().Length == 0);
        foreach (int max in new[] { 4, 5, 6, 7, 60000 })
            T("replay: whole characters in pieces of " + max, () => Replays("a😀é日\u001b[0mநன்றி😀😀x", max));
        T(
            "history: how fast (4 MB of output, then 100 copies)",
            () =>
            {
                var watch = Stopwatch.StartNew();
                var history = new SessionHistory();
                var piece = Encoding.UTF8.GetBytes(new string('x', 1023) + "\n");
                for (int i = 0; i < 4096; i++)
                    history.Append(piece, 1024);
                for (int i = 0; i < 100; i++)
                    history.Copy();
                return watch.ElapsedMilliseconds < 2000;
            }
        );
        T("frame: empty", () => FrameSurvives((byte)'L', 0, new byte[0]));
        T("frame: text", () => FrameSurvives((byte)'O', 1000000, Encoding.UTF8.GetBytes("😀 done")));
        T("frame: large", () => FrameSurvives((byte)'Y', -1, new byte[3000000]));
        T("frame: cut off head", () => Refused(1, 2, 3));
        T("frame: cut off payload", () => Refused(65, 0, 0, 0, 0, 5, 0, 0, 0, 1));
        T("frame: too large", () => Refused(65, 0, 0, 0, 0, 1, 0, 0, 4));
        T("frame: negative length", () => Refused(65, 0, 0, 0, 0, 255, 255, 255, 255));
    }
}
