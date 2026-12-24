using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

// Plain text from saved terminal output. VtText.Strip removes escape sequences; VtScreen is a small screen model
// whose Lines() are the scrollback and the screen as a person sees them. It is not a full terminal: unknown sequences
// are ignored.
enum VtState
{
    Text,
    Esc,
    Csi,

    // OSC, DCS and the other strings
    Str,

    // ESC inside a string
    StrEsc,

    // one more character of a charset sequence
    Charset,
}

// Reads escape sequences one character at a time. A sequence can never hide the rest of the output, which would blind
// the screen check of the fence: CAN and SUB end it, an ESC in a string starts a new one, and it has a length limit.
static class VtRules
{
    const int MaxSequence = 4096;

    public static bool IsCancel(char c) => c == '\x18' || c == '\x1a';

    // True when the sequence ends here without a result.
    public static bool Aborts(VtState st, char c, ref int length) =>
        st >= VtState.Csi && st <= VtState.StrEsc && (IsCancel(c) || ++length > MaxSequence);

    public static VtState AfterEsc(char c)
    {
        switch (c)
        {
            case '[':
                return VtState.Csi;
            case ']':
            case 'P':
            case 'X':
            case '^':
            case '_':
                return VtState.Str;
            case '(':
            case ')':
            case '*':
            case '+':
            case '#':
            case '%':
                return VtState.Charset;
            default:
                return VtState.Text;
        }
    }

    public static bool EndsCsi(char c) => c >= '@' && c <= '~';

    // U+0080..U+009F are not control sequences in decoded text; they are dropped.
    public static bool Printable(char c) => c >= ' ' && !(c >= '\x7f' && c <= '\x9f');
}

static class VtText
{
    // Sequences removed; CR, LF and CR LF become line breaks.
    public static string Strip(string s)
    {
        var sb = new StringBuilder(s.Length);
        var st = VtState.Text;
        int length = 0;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (VtRules.Aborts(st, c, ref length))
            {
                st = VtState.Text;
                length = 0;
                if (VtRules.IsCancel(c))
                    continue;
            }
            switch (st)
            {
                case VtState.Text:
                    if (c == '\x1b')
                        st = VtState.Esc;
                    else if (c == '\r')
                    {
                        bool lineFeedNext = i + 1 < s.Length && s[i + 1] == '\n';
                        if (!lineFeedNext)
                            sb.Append('\n');
                    }
                    else if (c == '\n' || c == '\t' || VtRules.Printable(c))
                        sb.Append(c);
                    break;
                case VtState.Esc:
                    length = 0;
                    if (c != '\x1b')
                        st = VtRules.AfterEsc(c);
                    break;
                case VtState.Csi:
                    if (VtRules.EndsCsi(c))
                        st = VtState.Text;
                    else if (c == '\x1b')
                        st = VtState.Esc;
                    break;
                case VtState.Str:
                    if (c == '\x07')
                        st = VtState.Text;
                    else if (c == '\x1b')
                        st = VtState.StrEsc;
                    break;
                case VtState.StrEsc:
                    if (c == '\\')
                        st = VtState.Text;
                    else
                    {
                        // the ESC started a new sequence: read this character again
                        st = VtState.Esc;
                        i--;
                    }
                    break;
                case VtState.Charset:
                    st = VtState.Text;
                    break;
            }
        }
        return sb.ToString();
    }
}

sealed class VtScreen
{
    readonly int cols,
        rows;
    const int MaxBack = 20000,
        MaxParameter = 10000;

    // One string per cell; a wide character has "" in its second cell.
    List<string[]> scr,
        mainSaved;
    readonly List<string> back = new List<string>();

    // cursor, scroll region, saved cursor
    int x,
        y,
        top,
        bot,
        sx,
        sy;

    // wrapNext: the last column is filled, the next character goes to a new line
    bool wrapNext,
        alt;

    VtState st;
    int length;
    readonly StringBuilder prm = new StringBuilder();
    char highSurrogate;

    public VtScreen(int cols, int rows)
    {
        this.cols = Math.Max(2, Math.Min(1000, cols));
        this.rows = Math.Max(1, Math.Min(500, rows));
        scr = Blank();
        bot = this.rows - 1;
    }

    List<string[]> Blank()
    {
        var l = new List<string[]>(rows);
        for (int i = 0; i < rows; i++)
            l.Add(Row());
        return l;
    }

    string[] Row()
    {
        var r = new string[cols];
        for (int i = 0; i < cols; i++)
            r[i] = " ";
        return r;
    }

    static int Width(int cp)
    {
        if (cp < 0x1100)
            return 1;
        var cat =
            cp <= 0xFFFF ? CharUnicodeInfo.GetUnicodeCategory((char)cp) : CharUnicodeInfo.GetUnicodeCategory(char.ConvertFromUtf32(cp), 0);
        if (cat == UnicodeCategory.NonSpacingMark || cat == UnicodeCategory.EnclosingMark || cat == UnicodeCategory.Format)
            return 0;
        if (
            (cp >= 0x1100 && cp <= 0x115F)
            || (cp >= 0x2E80 && cp <= 0xA4CF)
            || (cp >= 0xAC00 && cp <= 0xD7A3)
            || (cp >= 0xF900 && cp <= 0xFAFF)
            || (cp >= 0xFE30 && cp <= 0xFE4F)
            || (cp >= 0xFF00 && cp <= 0xFF60)
            || (cp >= 0xFFE0 && cp <= 0xFFE6)
            || (cp >= 0x1F300 && cp <= 0x1FAFF)
            || (cp >= 0x20000 && cp <= 0x3FFFD)
        )
            return 2;
        return 1;
    }

    void Put(string g, int w)
    {
        if (w == 0)
        {
            int px = x > 0 ? x - 1 : 0;
            if (wrapNext)
                px = cols - 1;
            while (px > 0 && scr[y][px] == "")
                px--;
            scr[y][px] += g;
            return;
        }
        if (wrapNext || x + w > cols)
        {
            x = 0;
            Lf();
            wrapNext = false;
        }
        scr[y][x] = g;
        if (w == 2 && x + 1 < cols)
            scr[y][x + 1] = "";
        x += w;
        if (x >= cols)
        {
            x = cols - 1;
            wrapNext = true;
        }
    }

    void Lf()
    {
        if (y == bot)
            ScrollUp(1);
        else if (y < rows - 1)
            y++;
    }

    void ScrollUp(int n)
    {
        for (int k = 0; k < n; k++)
        {
            var gone = scr[top];
            scr.RemoveAt(top);
            scr.Insert(bot, Row());
            if (top == 0 && !alt)
            {
                back.Add(Text(gone));
                if (back.Count > MaxBack)
                    back.RemoveRange(0, back.Count - MaxBack);
            }
        }
    }

    void ScrollDown(int n)
    {
        for (int k = 0; k < n; k++)
        {
            scr.RemoveAt(bot);
            scr.Insert(top, Row());
        }
    }

    static string Text(string[] r)
    {
        var sb = new StringBuilder();
        foreach (var c in r)
            sb.Append(c);
        return sb.ToString().TrimEnd();
    }

    void Erase(int row, int from, int to)
    {
        for (int i = Math.Max(0, from); i < Math.Min(cols, to); i++)
            scr[row][i] = " ";
    }

    public void Feed(string s)
    {
        foreach (char c in s)
            Step(c);
    }

    void Step(char c)
    {
        if (VtRules.Aborts(st, c, ref length))
        {
            st = VtState.Text;
            length = 0;
            prm.Clear();
            if (VtRules.IsCancel(c))
                return;
        }
        switch (st)
        {
            case VtState.Text:
                Ground(c);
                break;
            case VtState.Esc:
                length = 0;
                Esc(c);
                break;
            case VtState.Csi:
                if (VtRules.EndsCsi(c))
                {
                    st = VtState.Text;
                    Csi(c);
                }
                else if (c == '\x1b')
                    st = VtState.Esc;
                else
                    prm.Append(c);
                break;
            case VtState.Str:
                if (c == '\x07')
                    st = VtState.Text;
                else if (c == '\x1b')
                    st = VtState.StrEsc;
                break;
            case VtState.StrEsc:
                if (c == '\\')
                    st = VtState.Text;
                else
                {
                    st = VtState.Esc;
                    Step(c);
                }
                break;
            case VtState.Charset:
                st = VtState.Text;
                break;
        }
    }

    void Ground(char c)
    {
        if (char.IsHighSurrogate(c))
        {
            highSurrogate = c;
            return;
        }
        if (char.IsLowSurrogate(c) && highSurrogate != 0)
        {
            int cp = char.ConvertToUtf32(highSurrogate, c);
            highSurrogate = (char)0;
            Put(char.ConvertFromUtf32(cp), Width(cp));
            return;
        }
        highSurrogate = (char)0;
        switch (c)
        {
            case '\x1b':
                st = VtState.Esc;
                return;
            case '\r':
                x = 0;
                wrapNext = false;
                return;
            case '\n':
            case '\v':
            case '\f':
                Lf();
                wrapNext = false;
                return;
            case '\b':
                if (x > 0)
                    x--;
                wrapNext = false;
                return;
            case '\t':
                x = Math.Min(cols - 1, (x / 8 + 1) * 8);
                return;
        }
        if (VtRules.Printable(c))
            Put(c.ToString(), Width(c));
    }

    void Esc(char c)
    {
        st = VtRules.AfterEsc(c);
        switch (c)
        {
            case '[':
                prm.Clear();
                break;
            case '7':
                sx = x;
                sy = y;
                break;
            case '8':
                x = sx;
                y = sy;
                wrapNext = false;
                break;
            case 'D':
                Lf();
                break;
            case 'E':
                x = 0;
                Lf();
                break;
            case 'M':
                if (y == top)
                    ScrollDown(1);
                else if (y > 0)
                    y--;
                break;
            case 'c':
                scr = Blank();
                x = y = 0;
                top = 0;
                bot = rows - 1;
                alt = false;
                break;
        }
    }

    void Csi(char f)
    {
        string p = prm.ToString();
        bool priv = p.StartsWith("?") || p.StartsWith(">") || p.StartsWith("=");
        if (priv)
            p = p.Substring(1);
        var parts = p.Split(';');
        var a = new int[Math.Max(2, parts.Length)];
        for (int i = 0; i < parts.Length; i++)
        {
            int.TryParse(parts[i].Split(':')[0], out a[i]);
            a[i] = Math.Min(a[i], MaxParameter);
        }
        int n = Math.Max(1, a[0]);
        wrapNext = false;
        if (priv)
        {
            if ((f == 'h' || f == 'l') && (a[0] == 1049 || a[0] == 47 || a[0] == 1047))
            {
                if (f == 'h' && !alt)
                {
                    mainSaved = scr;
                    sx = x;
                    sy = y;
                    scr = Blank();
                    alt = true;
                }
                else if (f == 'l' && alt)
                {
                    scr = mainSaved ?? Blank();
                    alt = false;
                    x = sx;
                    y = sy;
                }
            }
            return;
        }
        switch (f)
        {
            case 'A':
                y = Math.Max(y >= top ? top : 0, y - n);
                break;
            case 'B':
                y = Math.Min(y <= bot ? bot : rows - 1, y + n);
                break;
            case 'C':
            case 'a':
                x = Math.Min(cols - 1, x + n);
                break;
            case 'D':
                x = Math.Max(0, x - n);
                break;
            case 'E':
                y = Math.Min(rows - 1, y + n);
                x = 0;
                break;
            case 'F':
                y = Math.Max(0, y - n);
                x = 0;
                break;
            case 'G':
            case '`':
                x = Math.Min(cols - 1, n - 1);
                break;
            case 'H':
            case 'f':
                y = Math.Min(rows - 1, Math.Max(1, a[0]) - 1);
                x = Math.Min(cols - 1, Math.Max(1, a[1]) - 1);
                break;
            case 'd':
                y = Math.Min(rows - 1, n - 1);
                break;
            case 'J':
                if (a[0] == 0)
                {
                    Erase(y, x, cols);
                    for (int r = y + 1; r < rows; r++)
                        Erase(r, 0, cols);
                }
                else if (a[0] == 1)
                {
                    Erase(y, 0, x + 1);
                    for (int r = 0; r < y; r++)
                        Erase(r, 0, cols);
                }
                else
                {
                    for (int r = 0; r < rows; r++)
                        Erase(r, 0, cols);
                    if (a[0] == 3)
                        back.Clear();
                }
                break;
            case 'K':
                if (a[0] == 0)
                    Erase(y, x, cols);
                else if (a[0] == 1)
                    Erase(y, 0, x + 1);
                else
                    Erase(y, 0, cols);
                break;
            case 'X':
                Erase(y, x, x + n);
                break;
            case 'P':
            {
                var r = scr[y];
                for (int i = x; i < cols; i++)
                    r[i] = i + n < cols ? r[i + n] : " ";
                break;
            }
            case '@':
            {
                var r = scr[y];
                for (int i = cols - 1; i >= x; i--)
                    r[i] = i - n >= x ? r[i - n] : " ";
                break;
            }
            case 'L':
                if (y >= top && y <= bot)
                    for (int k = 0; k < n; k++)
                    {
                        scr.RemoveAt(bot);
                        scr.Insert(y, Row());
                    }
                break;
            case 'M':
                if (y >= top && y <= bot)
                    for (int k = 0; k < n; k++)
                    {
                        scr.RemoveAt(y);
                        scr.Insert(bot, Row());
                    }
                break;
            case 'S':
                ScrollUp(Math.Min(n, rows));
                break;
            case 'T':
                ScrollDown(Math.Min(n, rows));
                break;
            case 'r':
            {
                int t = Math.Max(1, a[0]) - 1,
                    b = (parts.Length > 1 && a[1] > 0 ? a[1] : rows) - 1;
                if (b > rows - 1)
                    b = rows - 1;
                if (t < b)
                {
                    top = t;
                    bot = b;
                }
                x = 0;
                y = 0;
                break;
            }
            case 's':
                sx = x;
                sy = y;
                break;
            case 'u':
                x = sx;
                y = sy;
                break;
        }
    }

    public List<string> Screen()
    {
        var l = new List<string>(rows);
        foreach (var r in scr)
            l.Add(Text(r));
        return l;
    }

    // The scrollback and the screen, without the empty lines below the last text.
    public List<string> Lines()
    {
        var l = new List<string>(back);
        l.AddRange(Screen());
        int e = l.Count;
        while (e > 0 && l[e - 1].Length == 0)
            e--;
        return l.GetRange(0, e);
    }

    public int CursorX => x;
}
