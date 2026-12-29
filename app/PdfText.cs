using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

// Reads the text of a PDF without a package. It knows what programs that write PDFs use today; pictures, forms and scripts are
// left alone. A PDF is hostile: nothing in it is run, and depth, number, size and time of everything have a limit.
sealed class PdfText
{
    const int MostObjects = 400000,
        MostUnpacked = 128 * 1024 * 1024,
        MostDepth = 40,
        MostPages = 5000,
        MostForms = 6,
        MostSteps = 8000000, // things read, in all
        MostSigns = 16, // letters one number can stand for
        MostMs = 15000;

    sealed class Name
    {
        public string Text;
    }

    sealed class Ref
    {
        public int Number;
    }

    sealed class Word // an operator, or null, true and false
    {
        public string Text;
    }

    sealed class Data
    {
        public Dictionary<string, object> Info;
        public int From;
    }

    readonly byte[] all;
    readonly Dictionary<int, int> places = new Dictionary<int, int>(); // number of an object -> where it stands
    readonly Dictionary<int, object> known = new Dictionary<int, object>();
    readonly HashSet<int> reading = new HashSet<int>();
    readonly long end = Environment.TickCount64 + MostMs;
    long unpacked;
    int steps,
        most;

    // Everything that is copied or read counts, however often the file asks for it
    void Spend(long bytes)
    {
        if ((unpacked += bytes) > MostUnpacked || ++steps > MostSteps || (steps & 1023) == 0 && Late)
            throw new InvalidOperationException("too much in this file");
    }

    PdfText(byte[] bytes)
    {
        all = bytes;
    }

    static readonly Regex ObjectStart = new Regex(@"(?<![0-9])([0-9]{1,9})[ \r\n\t]{1,4}[0-9]{1,5}[ \r\n\t]{1,4}obj(?![a-z])", RegexOptions.CultureInvariant);

    // null = no pages with text were found
    public static string Read(byte[] bytes, int most, out bool locked)
    {
        locked = false;
        var pdf = new PdfText(bytes) { most = most };
        string raw = Encoding.Latin1.GetString(bytes);
        foreach (Match m in ObjectStart.Matches(raw))
        {
            if (pdf.places.Count >= MostObjects)
                break;
            // the last one counts: a changed PDF has the new object behind the old one
            pdf.places[int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)] = m.Index + m.Length;
        }
        if (Regex.IsMatch(raw, @"/Encrypt[ \r\n\t]{0,4}([0-9]{1,9}[ \r\n\t]|<<)", RegexOptions.NonBacktracking))
        {
            locked = true;
            return null;
        }
        var b = new StringBuilder();
        try
        {
            pdf.Packed();
            int number = 0;
            foreach (var page in pdf.Pages())
            {
                if (b.Length > most || pdf.Late)
                    break;
                number++;
                string text = pdf.Page(page);
                if (text.Length > 0)
                    b.Append("Page ").Append(number).Append('\n').Append(text).Append("\n\n");
            }
        }
        catch (InvalidOperationException) when (b.Length > 0)
        {
            // a limit was reached: the pages before it are read
        }
        return b.Length == 0 ? null : b.ToString().TrimEnd();
    }

    bool Late => Environment.TickCount64 > end;

    // ---------------- objects ----------------
    // Many objects lie packed together in others
    void Packed()
    {
        foreach (int number in places.Keys.ToArray())
        {
            if (Late)
                return;
            int at = places[number];
            // most objects are not looked at before they are needed
            if (all.AsSpan(at, Math.Min(400, all.Length - at)).IndexOf("/ObjStm"u8) < 0 || Get(number) is not Data d || Str(d.Info, "Type") != "ObjStm")
                continue;
            byte[] inside = Unpack(d);
            var p = new Reader(this, inside, 0);
            int count = Math.Min((int)Num(d.Info, "N"), MostObjects),
                first = (int)Num(d.Info, "First");
            var heads = new List<(int number, int at)>();
            for (int i = 0; i < count; i++)
                if (p.Next() is double n && p.Next() is double from)
                    heads.Add(((int)n, first + (int)from));
                else
                    break;
            foreach (var (n, from) in heads)
                if (!places.ContainsKey(n) && from >= 0 && from < inside.Length)
                    known[n] = new Reader(this, inside, from).Next();
        }
    }

    object Get(object o)
    {
        for (int i = 0; o is Ref r && i < 20; i++)
            o = Get(r.Number);
        return o is Ref ? null : o;
    }

    object Get(int number)
    {
        if (known.TryGetValue(number, out object o))
            return o;
        if (!places.TryGetValue(number, out int at) || !reading.Add(number))
            return null;
        if (Late)
            throw new InvalidOperationException("too much in this file");
        var p = new Reader(this, all, at);
        o = p.Next();
        if (o is Dictionary<string, object> info && p.Stream(out int from))
            o = new Data { Info = info, From = from };
        reading.Remove(number);
        return known[number] = o;
    }

    Dictionary<string, object> Dict(object o)
    {
        o = Get(o);
        return o as Dictionary<string, object> ?? (o as Data)?.Info;
    }

    object At(Dictionary<string, object> d, string key)
    {
        return d != null && d.TryGetValue(key, out object o) ? Get(o) : null;
    }

    string Str(Dictionary<string, object> d, string key)
    {
        return (At(d, key) as Name)?.Text;
    }

    double Num(Dictionary<string, object> d, string key, double otherwise = 0)
    {
        return At(d, key) is double n && Math.Abs(n) < 1e9 ? n : otherwise;
    }

    // Reads the objects one after the other
    sealed class Reader
    {
        readonly PdfText pdf;
        readonly byte[] s;
        public int I;
        int depth;

        public Reader(PdfText pdf, byte[] s, int from)
        {
            (this.pdf, this.s, I) = (pdf, s, from);
        }

        static bool Space(byte c)
        {
            return c is 0 or 9 or 10 or 12 or 13 or 32;
        }

        static bool Ends(byte c)
        {
            return Space(c) || "()<>[]{}/%"u8.IndexOf(c) >= 0;
        }

        void Skip()
        {
            for (; I < s.Length; I++)
                if (s[I] == '%')
                    while (I < s.Length && s[I] != 10 && s[I] != 13)
                        I++;
                else if (!Space(s[I]))
                    return;
        }

        // null = the end
        public object Next()
        {
            pdf.Spend(0);
            Skip();
            if (I >= s.Length)
                return null;
            byte c = s[I];
            if (c == '/')
                return Named();
            if (c == '(')
                return Text();
            if (c == '<')
                return I + 1 < s.Length && s[I + 1] == '<' ? Dictionary() : Hex();
            if (c == '[')
            {
                I++;
                var list = new List<object>();
                if (++depth > MostDepth)
                    throw new InvalidDataException("too deep");
                while (Next() is { } o && !(o is Word { Text: "]" }))
                    list.Add(o);
                depth--;
                return list;
            }
            if (c is (byte)']' or (byte)'{' or (byte)'}' or (byte)')')
            {
                I++;
                return new Word { Text = ((char)c).ToString() };
            }
            if (c == '>')
            {
                I += I + 1 < s.Length && s[I + 1] == '>' ? 2 : 1;
                return new Word { Text = ">>" };
            }
            int from = I;
            while (I < s.Length && !Ends(s[I]))
                I++;
            string word = Encoding.Latin1.GetString(s, from, Math.Min(I - from, 64));
            if (!Number(word, out double n))
                return new Word { Text = word };
            // "12 0 R" is the object 12
            if (n >= 0 && n % 1 == 0 && n < int.MaxValue)
            {
                int j = I;
                while (j < s.Length && Space(s[j]))
                    j++;
                int digits = j;
                while (j < s.Length && s[j] >= '0' && s[j] <= '9')
                    j++;
                if (j > digits && j < s.Length && Space(s[j]))
                {
                    while (j < s.Length && Space(s[j]))
                        j++;
                    if (j < s.Length && s[j] == 'R' && (j + 1 == s.Length || Ends(s[j + 1])))
                    {
                        I = j + 1;
                        return new Ref { Number = (int)n };
                    }
                }
            }
            return n;
        }

        static bool Number(string word, out double n)
        {
            return double.TryParse(word, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out n);
        }

        Name Named()
        {
            var b = new StringBuilder();
            for (I++; I < s.Length && !Ends(s[I]); I++)
                if (s[I] == '#' && I + 2 < s.Length && Uri.IsHexDigit((char)s[I + 1]) && Uri.IsHexDigit((char)s[I + 2]))
                {
                    b.Append((char)(Uri.FromHex((char)s[I + 1]) * 16 + Uri.FromHex((char)s[I + 2])));
                    I += 2;
                }
                else
                    b.Append((char)s[I]);
            return new Name { Text = b.ToString() };
        }

        Dictionary<string, object> Dictionary()
        {
            I += 2;
            var d = new Dictionary<string, object>();
            if (++depth > MostDepth)
                throw new InvalidDataException("too deep");
            while (Next() is { } key && !(key is Word { Text: ">>" or "endobj" }))
                if (key is Name name)
                {
                    object value = Next();
                    if (value is Word { Text: ">>" })
                        break;
                    d[name.Text] = value;
                }
            depth--;
            return d;
        }

        byte[] Text()
        {
            var b = new MemoryStream();
            int open = 1;
            for (I++; I < s.Length; I++)
            {
                byte c = s[I];
                if (c == '\\' && I + 1 < s.Length)
                {
                    c = s[++I];
                    if (c >= '0' && c <= '7')
                    {
                        int n = 0;
                        for (int k = 0; k < 3 && I < s.Length && s[I] >= '0' && s[I] <= '7'; k++, I++)
                            n = n * 8 + s[I] - '0';
                        I--;
                        b.WriteByte((byte)n);
                    }
                    else if (c == 13 || c == 10)
                        I += c == 13 && I + 1 < s.Length && s[I + 1] == 10 ? 1 : 0; // the line goes on
                    else
                        b.WriteByte(c == 'n' ? (byte)10 : c == 'r' ? (byte)13 : c == 't' ? (byte)9 : c == 'b' ? (byte)8 : c == 'f' ? (byte)12 : c);
                    continue;
                }
                open += c == '(' ? 1 : c == ')' ? -1 : 0;
                if (open == 0)
                {
                    I++;
                    break;
                }
                b.WriteByte(c);
            }
            pdf.Spend(b.Length);
            return b.ToArray();
        }

        byte[] Hex()
        {
            var b = new MemoryStream();
            int half = -1;
            for (I++; I < s.Length && s[I] != '>'; I++)
                if (Uri.IsHexDigit((char)s[I]))
                {
                    int n = Uri.FromHex((char)s[I]);
                    if (half < 0)
                        half = n;
                    else
                    {
                        b.WriteByte((byte)(half * 16 + n));
                        half = -1;
                    }
                }
            I++;
            if (half >= 0)
                b.WriteByte((byte)(half * 16));
            pdf.Spend(b.Length);
            return b.ToArray();
        }

        // Does the packed part of an object begin here?
        public bool Stream(out int from)
        {
            Skip();
            from = I + 6;
            if (I + 6 > s.Length || !s.AsSpan(I, 6).SequenceEqual("stream"u8))
                return false;
            if (from < s.Length && s[from] == 13)
                from++;
            if (from < s.Length && s[from] == 10)
                from++;
            return true;
        }

        // The picture in the middle of a page: nothing in it is an operator
        public void SkipPicture()
        {
            for (; I + 2 < s.Length; I++)
                if (Space(s[I]) && s[I + 1] == 'E' && s[I + 2] == 'I' && (I + 3 == s.Length || Space(s[I + 3])))
                {
                    I += 3;
                    return;
                }
            I = s.Length;
        }
    }

    // ---------------- packed parts ----------------
    byte[] Unpack(Data d)
    {
        int length = (int)Num(d.Info, "Length", -1);
        // a wrong length is common; the word at the end is right
        if (length < 0 || d.From + (long)length > all.Length || all.AsSpan(d.From + length, Math.Min(20, all.Length - d.From - length)).IndexOf("endstream"u8) < 0)
        {
            length = all.AsSpan(d.From).IndexOf("endstream"u8);
            if (length < 0)
                length = all.Length - d.From;
        }
        Spend(length);
        byte[] bytes = all.AsSpan(d.From, length).ToArray();
        var filters = List(At(d.Info, "Filter") ?? At(d.Info, "F"));
        var how = List(At(d.Info, "DecodeParms") ?? At(d.Info, "DP"));
        for (int i = 0; i < filters.Count && i < 5; i++)
            switch ((Get(filters[i]) as Name)?.Text)
            {
                case "FlateDecode":
                case "Fl":
                    bytes = Rows(Inflate(bytes), i < how.Count ? Dict(how[i]) : null);
                    break;
                case "ASCIIHexDecode":
                case "AHx":
                    bytes = FromHex(bytes);
                    break;
                case "ASCII85Decode":
                case "A85":
                    bytes = From85(bytes);
                    break;
                default:
                    return Array.Empty<byte>(); // pictures, and kinds nobody writes text with today
            }
        return bytes;
    }

    List<object> List(object o)
    {
        o = Get(o);
        return o == null ? new List<object>()
            : o as List<object> ?? new List<object> { o };
    }

    byte[] Inflate(byte[] bytes)
    {
        using var to = new MemoryStream();
        var some = new byte[32768];
        try
        {
            using var from = new ZLibStream(new MemoryStream(bytes), CompressionMode.Decompress);
            for (int n; (n = from.Read(some, 0, some.Length)) > 0; )
            {
                Spend(n);
                to.Write(some, 0, n);
            }
        }
        catch (InvalidDataException)
        {
            // what came out before the broken place is still text
        }
        return to.ToArray();
    }

    // Packed rows are often written as the difference to the row above
    static byte[] Rows(byte[] s, Dictionary<string, object> how)
    {
        double Value(string k, double otherwise) => how != null && how.TryGetValue(k, out object o) && o is double n ? n : otherwise;
        if (Value("Predictor", 1) < 10)
            return s;
        int size = Math.Clamp((int)(Value("Colors", 1) * Value("BitsPerComponent", 8) / 8), 1, 64),
            row = (int)Math.Clamp((Value("Columns", 1) * Value("Colors", 1) * Value("BitsPerComponent", 8) + 7) / 8, 1, 1 << 20);
        var to = new byte[s.Length / (row + 1) * row];
        for (int r = 0; (r + 1) * (row + 1) <= s.Length; r++)
            for (int i = 0; i < row; i++)
            {
                int at = r * row + i,
                    left = i >= size ? to[at - size] : 0,
                    up = r > 0 ? to[at - row] : 0,
                    corner = r > 0 && i >= size ? to[at - row - size] : 0,
                    guess = left + up - corner;
                int a = Math.Abs(guess - left),
                    b = Math.Abs(guess - up),
                    c = Math.Abs(guess - corner);
                to[at] = (byte)(
                    s[r * (row + 1) + 1 + i]
                    + s[r * (row + 1)] switch
                    {
                        1 => left,
                        2 => up,
                        3 => (left + up) / 2,
                        4 => a <= b && a <= c ? left : b <= c ? up : corner,
                        _ => 0,
                    }
                );
            }
        return to;
    }

    static byte[] FromHex(byte[] s)
    {
        var digits = s.TakeWhile(c => c != '>').Where(c => Uri.IsHexDigit((char)c)).Select(c => Uri.FromHex((char)c)).ToList();
        if (digits.Count % 2 == 1)
            digits.Add(0);
        return Enumerable.Range(0, digits.Count / 2).Select(i => (byte)(digits[i * 2] * 16 + digits[i * 2 + 1])).ToArray();
    }

    static byte[] From85(byte[] s)
    {
        var to = new MemoryStream();
        long n = 0;
        int count = 0;
        void Out(int bytes)
        {
            for (int k = 0; k < bytes; k++)
                to.WriteByte((byte)(n >> (24 - 8 * k)));
            (n, count) = (0, 0);
        }
        foreach (byte c in s)
        {
            if (c == '~')
                break;
            if (c == 'z' && count == 0)
                Out(4);
            else if (c >= '!' && c <= 'u')
            {
                n = n * 85 + c - '!';
                if (++count == 5)
                    Out(4);
            }
        }
        if (count > 1)
        {
            int bytes = count - 1;
            for (; count < 5; count++)
                n = n * 85 + 84;
            Out(bytes);
        }
        return to.ToArray();
    }

    // ---------------- pages ----------------
    sealed class Sheet
    {
        public object Contents;
        public Dictionary<string, object> Uses;
    }

    IEnumerable<Sheet> Pages()
    {
        var found = new List<Sheet>();
        var seen = new HashSet<object>();
        void Walk(object o, Dictionary<string, object> uses, int depth)
        {
            var d = Dict(o);
            if (d == null || depth > MostDepth || found.Count >= MostPages || !seen.Add(d) || Late)
                return;
            uses = Dict(d.GetValueOrDefault("Resources")) ?? uses;
            if (At(d, "Kids") is List<object> kids)
                foreach (object k in kids)
                    Walk(k, uses, depth + 1);
            else
                found.Add(new Sheet { Contents = d.GetValueOrDefault("Contents"), Uses = uses });
        }
        var numbers = places.Keys.Concat(known.Keys).Distinct().OrderBy(n => n).ToList();
        // the last catalog is the one that counts
        foreach (int n in numbers.AsEnumerable().Reverse())
            if (Get(n) is Dictionary<string, object> d && Str(d, "Type") == "Catalog")
            {
                Walk(d.GetValueOrDefault("Pages"), null, 0);
                if (found.Count > 0)
                    return found;
            }
        foreach (int n in numbers)
            if (Get(n) is Dictionary<string, object> d && Str(d, "Type") == "Page")
                Walk(d, null, 0);
        return found;
    }

    string Page(Sheet page)
    {
        var all = new MemoryStream();
        foreach (object o in List(page.Contents))
            if (Get(o) is Data d)
            {
                all.Write(Unpack(d));
                all.WriteByte(10);
            }
        var text = new Lines();
        Run(all.ToArray(), page.Uses, text, Matrix.One, 0);
        return text.ToString();
    }

    readonly struct Matrix
    {
        public readonly double A,
            B,
            C,
            D,
            E,
            F;
        public static readonly Matrix One = new Matrix(1, 0, 0, 1, 0, 0);

        public Matrix(double a, double b, double c, double d, double e, double f)
        {
            (A, B, C, D, E, F) = (a, b, c, d, e, f);
        }

        // first this, then the other
        public Matrix Then(Matrix m)
        {
            return new Matrix(A * m.A + B * m.C, A * m.B + B * m.D, C * m.A + D * m.C, C * m.B + D * m.D, E * m.A + F * m.C + m.E, E * m.B + F * m.D + m.F);
        }
    }

    // Puts the pieces together: a new line where the text goes down, a space where a gap is
    sealed class Lines
    {
        readonly StringBuilder b = new StringBuilder();
        double x,
            y,
            size;
        bool any;
        public int Length;

        public void Add(string text, double fromX, double fromY, double toX, double toY, double height)
        {
            if (text.Length == 0)
                return;
            Length += text.Length;
            if (any)
            {
                double line = Math.Max(1e-6, Math.Max(size, height)),
                    down = Math.Abs(fromY - y),
                    gap = fromX - x;
                if (down > line * 0.5 || gap < -line * 2)
                    b.Append(down > line * 1.9 ? "\n\n" : "\n");
                else if ((gap > line * 0.17 || gap < -line * 0.6) && !char.IsWhiteSpace(text[0]) && b.Length > 0 && !char.IsWhiteSpace(b[^1]))
                    b.Append(gap > line * 2.5 ? "  " : " ");
            }
            b.Append(text);
            (x, y, size, any) = (toX, toY, height, true);
        }

        public override string ToString()
        {
            var clean = new StringBuilder(b.Length);
            foreach (char c in b.ToString())
                clean.Append(c == '\u00a0' ? ' ' : c is '\n' or '\t' || !char.IsControl(c) ? c.ToString() : "");
            return string.Join("\n", clean.ToString().Split('\n').Select(l => l.TrimEnd())).Trim();
        }
    }

    void Run(byte[] program, Dictionary<string, object> uses, Lines to, Matrix start, int form)
    {
        var fonts = Dict(At(uses, "Font"));
        var stack = new List<object>();
        var kept = new Stack<(Matrix, Font, double, double, double, double, double)>();
        Matrix page = start,
            line = Matrix.One,
            text = Matrix.One;
        Font font = null;
        double size = 1,
            letter = 0,
            word = 0,
            wide = 1,
            lead = 0;
        var p = new Reader(this, program, 0);
        double N(int fromEnd) => stack.Count >= fromEnd && stack[^fromEnd] is double n && Math.Abs(n) < 1e9 ? n : 0;
        void Down(double x, double y) => text = line = new Matrix(1, 0, 0, 1, x, y).Then(line);
        void Say(object o)
        {
            if (o is not byte[] s || font == null)
                return;
            Matrix from = text.Then(page);
            var said = new StringBuilder();
            double width = 0;
            foreach (var (what, w, isSpace) in font.Read(s))
            {
                if (said.Length <= most)
                    said.Append(what);
                width += (w * size + letter + (isSpace ? word : 0)) * wide;
            }
            text = new Matrix(1, 0, 0, 1, width, 0).Then(text);
            Matrix till = text.Then(page);
            // along the line of the text, so that turned text is read too
            double along = Math.Sqrt(from.A * from.A + from.B * from.B),
                ax = along > 0 ? from.A / along : 1,
                ay = along > 0 ? from.B / along : 0;
            to.Add(said.ToString(), from.E * ax + from.F * ay, from.F * ax - from.E * ay, till.E * ax + till.F * ay, till.F * ax - till.E * ay, Math.Abs(size) * Math.Sqrt(from.C * from.C + from.D * from.D));
        }
        for (int guard = 0; p.Next() is { } o; guard++)
        {
            if (to.Length > most || (guard & 1023) == 0 && Late)
                return;
            if (o is not Word { Text: var op })
            {
                if (stack.Count < 200)
                    stack.Add(o);
                continue;
            }
            switch (op)
            {
                case "q":
                    if (kept.Count < 200)
                        kept.Push((page, font, size, letter, word, wide, lead));
                    break;
                case "Q":
                    if (kept.Count > 0)
                        (page, font, size, letter, word, wide, lead) = kept.Pop();
                    break;
                case "cm":
                    page = new Matrix(N(6), N(5), N(4), N(3), N(2), N(1)).Then(page);
                    break;
                case "BT":
                    text = line = Matrix.One;
                    break;
                case "Tf":
                    size = N(1);
                    font = stack.Count >= 2 && stack[^2] is Name f && fonts != null ? FontOf(fonts.GetValueOrDefault(f.Text)) : null;
                    break;
                case "Tc":
                    letter = N(1);
                    break;
                case "Tw":
                    word = N(1);
                    break;
                case "Tz":
                    wide = N(1) / 100;
                    break;
                case "TL":
                    lead = N(1);
                    break;
                case "Td":
                    Down(N(2), N(1));
                    break;
                case "TD":
                    lead = -N(1);
                    Down(N(2), N(1));
                    break;
                case "Tm":
                    text = line = new Matrix(N(6), N(5), N(4), N(3), N(2), N(1));
                    break;
                case "T*":
                    Down(0, -lead);
                    break;
                case "Tj":
                    Say(stack.LastOrDefault());
                    break;
                case "'":
                    Down(0, -lead);
                    Say(stack.LastOrDefault());
                    break;
                case "\"":
                    (word, letter) = (N(3), N(2));
                    Down(0, -lead);
                    Say(stack.LastOrDefault());
                    break;
                case "TJ":
                    foreach (object part in stack.LastOrDefault() as List<object> ?? new List<object>())
                        if (part is double move)
                            text = new Matrix(1, 0, 0, 1, -move / 1000 * size * wide, 0).Then(text);
                        else
                            Say(part);
                    break;
                case "ID":
                    p.SkipPicture();
                    break;
                case "Do":
                    if (form < MostForms && stack.LastOrDefault() is Name x && Dict(At(uses, "XObject"))?.GetValueOrDefault(x.Text) is { } what && Get(what) is Data d && Str(d.Info, "Subtype") == "Form")
                    {
                        var m = At(d.Info, "Matrix") as List<object>;
                        double M(int i, double otherwise) => m?.Count == 6 && Get(m[i]) is double n && Math.Abs(n) < 1e9 ? n : otherwise;
                        Run(Unpack(d), Dict(At(d.Info, "Resources")) ?? uses, to, new Matrix(M(0, 1), M(1, 0), M(2, 0), M(3, 1), M(4, 0), M(5, 0)).Then(page), form + 1);
                    }
                    break;
            }
            stack.Clear();
        }
    }

    // ---------------- fonts: from the numbers in the page to letters ----------------
    readonly Dictionary<object, Font> fonts = new Dictionary<object, Font>();

    Font FontOf(object o)
    {
        var d = Dict(o);
        if (d == null)
            return null;
        if (!fonts.TryGetValue(d, out var f))
            fonts[d] = f = new Font(this, d);
        return f;
    }

    sealed class Font
    {
        const int MostLetters = 200000;
        readonly bool two; // two bytes are one letter
        readonly Dictionary<int, string> letters = new Dictionary<int, string>();
        readonly Dictionary<int, double> widths = new Dictionary<int, double>();
        readonly double other = 0.5;

        public Font(PdfText pdf, Dictionary<string, object> d)
        {
            two = pdf.Str(d, "Subtype") == "Type0";
            if (two)
            {
                var inner = pdf.Dict(pdf.List(d.GetValueOrDefault("DescendantFonts")).FirstOrDefault());
                other = pdf.Num(inner, "DW", 1000) / 1000;
                Wide(pdf, pdf.List(inner?.GetValueOrDefault("W")));
            }
            else
            {
                Simple(pdf, d);
                double unit = pdf.Str(d, "Subtype") == "Type3" && pdf.At(d, "FontMatrix") is List<object> { Count: 6 } m && pdf.Get(m[0]) is double a ? Math.Abs(a) : 0.001;
                int code = (int)pdf.Num(d, "FirstChar");
                foreach (object w in pdf.List(d.GetValueOrDefault("Widths")).Take(256))
                    widths[code++] = pdf.Get(w) is double n ? n * unit : other;
            }
            if (pdf.At(d, "ToUnicode") is Data map)
                Map(pdf, pdf.Unpack(map));
        }

        public IEnumerable<(string, double, bool)> Read(byte[] s)
        {
            int step = two ? 2 : 1;
            for (int i = 0; i + step <= s.Length; i += step)
            {
                int code = two ? s[i] << 8 | s[i + 1] : s[i];
                yield return (letters.GetValueOrDefault(code, ""), widths.GetValueOrDefault(code, other), !two && code == 32);
            }
        }

        // [ 5 [500 600] 10 20 500 ]: single ones from 5 on, and all from 10 to 20
        void Wide(PdfText pdf, List<object> list)
        {
            for (int i = 0; i + 1 < list.Count && widths.Count < MostLetters; )
            {
                if (pdf.Get(list[i]) is not double first)
                    return;
                object next = pdf.Get(list[i + 1]);
                if (next is List<object> each)
                {
                    for (int k = 0; k < each.Count && k < 65536 && Math.Abs(first) < 65536; k++)
                        widths[(int)first + k] = pdf.Get(each[k]) is double n ? n / 1000 : other;
                    i += 2;
                }
                else if (next is double last && i + 2 < list.Count && pdf.Get(list[i + 2]) is double w)
                {
                    for (int c = (int)Math.Max(first, 0); c <= last && c < 65536; c++)
                    {
                        pdf.Spend(0);
                        widths[c] = w / 1000;
                    }
                    i += 3;
                }
                else
                    return;
            }
        }

        void Simple(PdfText pdf, Dictionary<string, object> d)
        {
            object how = pdf.At(d, "Encoding");
            string start = (how as Name)?.Text ?? pdf.Str(how as Dictionary<string, object>, "BaseEncoding");
            var set = CodePagesEncodingProvider.Instance.GetEncoding(start == "MacRomanEncoding" ? 10000 : 1252);
            for (int i = 32; i < 256; i++)
                letters[i] = set.GetString(new[] { (byte)i });
            int code = 0;
            foreach (object o in pdf.List((how as Dictionary<string, object>)?.GetValueOrDefault("Differences")).Take(2000))
                if (pdf.Get(o) is double n)
                    code = (int)n;
                else if (pdf.Get(o) is Name name)
                    letters[code++] = Letter(name.Text);
        }

        static readonly Dictionary<string, string> Names = Named();

        static Dictionary<string, string> Named()
        {
            var d = new Dictionary<string, string>();
            string[] all = (
                "space   exclam ! quotedbl \" numbersign # dollar $ percent % ampersand & quotesingle ' parenleft ( parenright ) asterisk * plus + comma , hyphen - period . slash / "
                + "zero 0 one 1 two 2 three 3 four 4 five 5 six 6 seven 7 eight 8 nine 9 colon : semicolon ; less < equal = greater > question ? at @ bracketleft [ backslash \\ bracketright ] "
                + "asciicircum ^ underscore _ grave ` braceleft { bar | braceright } asciitilde ~ quoteleft ‘ quoteright ’ quotedblleft “ quotedblright ” quotesinglbase ‚ quotedblbase „ "
                + "endash – emdash — bullet • ellipsis … fi fi fl fl ff ff ffi ffi ffl ffl germandbls ß ae æ AE Æ oe œ OE Œ oslash ø Oslash Ø aring å Aring Å dotlessi ı lslash ł Lslash Ł eth ð Eth Ð thorn þ Thorn Þ "
                + "copyright © registered ® trademark ™ degree ° section § paragraph ¶ Euro € sterling £ yen ¥ cent ¢ currency ¤ plusminus ± multiply × divide ÷ minus − periodcentered · guillemotleft « guillemotright » guilsinglleft ‹ guilsinglright › "
                + "onehalf ½ onequarter ¼ threequarters ¾ onesuperior ¹ twosuperior ² threesuperior ³ ordfeminine ª ordmasculine º mu µ exclamdown ¡ questiondown ¿ dagger † daggerdbl ‡ nbspace   sfthyphen -"
            ).Split(' ');
            // "space" and "nbspace" stand before two spaces
            for (int i = 0; i + 1 < all.Length; i += 2)
                if (all[i].Length == 0)
                    i--;
                else
                    d[all[i]] = all[i + 1].Length == 0 ? " " : all[i + 1];
            return d;
        }

        static readonly (string, char)[] Marks =
        {
            ("acute", '\u0301'),
            ("grave", '\u0300'),
            ("circumflex", '\u0302'),
            ("dieresis", '\u0308'),
            ("tilde", '\u0303'),
            ("caron", '\u030c'),
            ("cedilla", '\u0327'),
            ("ring", '\u030a'),
            ("ogonek", '\u0328'),
            ("macron", '\u0304'),
            ("breve", '\u0306'),
            ("dotaccent", '\u0307'),
            ("hungarumlaut", '\u030b'),
        };

        static string Letter(string name)
        {
            int dot = name.IndexOf('.');
            if (dot > 0)
                name = name.Substring(0, dot);
            if (name.Length == 1)
                return name;
            if (Names.TryGetValue(name, out string s))
                return s;
            foreach (var (mark, sign) in Marks)
                if (name.Length == mark.Length + 1 && name.EndsWith(mark, StringComparison.Ordinal))
                    return (name[0].ToString() + sign).Normalize(NormalizationForm.FormC);
            string hex = name.StartsWith("uni", StringComparison.Ordinal) ? name.Substring(3) : name.StartsWith('u') ? name.Substring(1) : "";
            return hex.Length >= 4 && int.TryParse(hex.AsSpan(0, name.StartsWith("uni", StringComparison.Ordinal) ? 4 : hex.Length), NumberStyles.AllowHexSpecifier, null, out int n) ? One(n) : "";
        }

        static string One(int n)
        {
            return n < 32 || n > 0x10ffff || n >= 0xd800 && n < 0xe000 ? "" : char.ConvertFromUtf32(n);
        }

        static string Unicode(byte[] s)
        {
            return s.Length == 1 ? One(s[0]) : Encoding.BigEndianUnicode.GetString(s, 0, Math.Min(s.Length & ~1, MostSigns * 2));
        }

        static int Code(byte[] s)
        {
            return s.Length == 1 ? s[0] : s.Length == 2 ? s[0] << 8 | s[1] : -1;
        }

        // <01> <0041>, or from <01> to <05> it is <0041> and the next ones
        void Map(PdfText pdf, byte[] s)
        {
            var p = new Reader(pdf, s, 0);
            var some = new List<object>();
            while (p.Next() is { } o)
            {
                if (o is not Word { Text: var op })
                {
                    if (some.Count < MostLetters)
                        some.Add(o);
                    continue;
                }
                if (op == "endbfchar")
                    for (int i = 0; i + 1 < some.Count; i += 2)
                        if (some[i] is byte[] from && some[i + 1] is byte[] to)
                            letters[Code(from)] = Unicode(to);
                if (op == "endbfrange")
                    for (int i = 0; i + 2 < some.Count; i += 3)
                    {
                        if (some[i] is not byte[] a || some[i + 1] is not byte[] z)
                            continue;
                        int first = Code(a),
                            last = Code(z);
                        for (int k = 0; first >= 0 && first + k <= last && letters.Count < MostLetters; k++)
                        {
                            pdf.Spend(0);
                            if (some[i + 2] is List<object> each)
                                letters[first + k] = k < each.Count && each[k] is byte[] one ? Unicode(one) : "";
                            else if (some[i + 2] is byte[] { Length: > 0 } start)
                            {
                                string first1 = Unicode(start);
                                letters[first + k] = first1.Length == 0 ? "" : first1.Substring(0, first1.Length - 1) + (char)(first1[^1] + k);
                            }
                        }
                    }
                some.Clear();
            }
        }
    }
}
