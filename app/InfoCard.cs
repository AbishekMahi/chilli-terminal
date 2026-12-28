using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

// The card of "chilli-cli info": Chilli's own pepper beside the facts of this computer. Plain values in, lines out. Colours
// are the terminal's own 16 and the 256 that every terminal of both systems has.
static class InfoCard
{
    public sealed class Facts
    {
        public string Title, // "name@computer", only when asked for
            Version,
            Os,
            Model,
            Processor,
            Graphics,
            Shell,
            Theme;
        public SystemNow Now = new SystemNow();
        public TimeSpan? Uptime;
    }

    // Chilli's pepper, two pixels to a character cell: g stem, G leaf, r skin, d shade, h shine, dot = nothing
    static readonly string[] Pepper =
    {
        "..........gg....",
        ".........gg.....",
        "........gg......",
        ".....GGGGGGG....",
        "....GGGGGGGGG...",
        "...rrrGrrrGrrd..",
        "..rrhhrrrrrrrdd.",
        "..rhhrrrrrrrrdd.",
        "..rhrrrrrrrrrdd.",
        "..rhrrrrrrrrdd..",
        "..rrrrrrrrrrdd..",
        "...rrrrrrrrdd...",
        "...rrrrrrrdd....",
        "....rrrrrdd.....",
        "....rrrrdd......",
        "...rrrrdd.......",
        "..rrrdd.........",
        ".rrdd...........",
        "rdd.............",
        "d...............",
    };

    const int LogoWidth = 16,
        Gap = 4,
        RuleWidth = 40,
        SideBySide = 60,
        LabelWidth = 11,
        BarWidth = 16,
        MaxDisks = 3,
        Busy = 75,
        Full = 90;

    // the colours of the pepper, and a grey that can be read on dark and on light
    const int Leaf = 70,
        Amber = 178,
        Skin = 160,
        Grey = 245;
    const string Reset = "\x1b[0m";

    static string Paint(string text, int colour, bool bold = false)
    {
        return "\x1b[" + (bold ? "1;" : "") + "38;5;" + colour + "m" + text + Reset;
    }

    static int Colour(char pixel)
    {
        switch (pixel)
        {
            case 'g':
                return 64;
            case 'G':
                return 70;
            case 'r':
                return 160;
            case 'd':
                return 124;
            case 'h':
                return 210;
            default:
                return -1;
        }
    }

    static List<string> Logo(bool colour)
    {
        var lines = new List<string>();
        for (int y = 0; y < Pepper.Length; y += 2)
        {
            var line = new StringBuilder();
            for (int x = 0; x < LogoWidth; x++)
            {
                int top = Colour(Pepper[y][x]),
                    low = Colour(Pepper[y + 1][x]);
                char glyph =
                    top < 0 && low < 0 ? ' '
                    : low < 0 ? '▀'
                    : top < 0 ? '▄'
                    : colour && top != low ? '▀'
                    : '█';
                if (!colour || glyph == ' ')
                {
                    line.Append(glyph);
                    continue;
                }
                line.Append("\x1b[38;5;").Append(top >= 0 ? top : low);
                if (glyph == '▀' && low >= 0)
                    line.Append(";48;5;").Append(low);
                line.Append('m').Append(glyph).Append("\x1b[0m");
            }
            lines.Add(line.ToString());
        }
        return lines;
    }

    // how many cells a character takes: 2 for the wide ones of Asian scripts and most emoji, 0 for marks
    public static int Width(int cp)
    {
        if (cp < 0x300)
            return 1;
        var category = CharUnicodeInfo.GetUnicodeCategory(cp);
        if (category == UnicodeCategory.NonSpacingMark || category == UnicodeCategory.EnclosingMark || category == UnicodeCategory.Format)
            return 0;
        return
            cp >= 0x1100 && cp <= 0x115F
            || cp >= 0x2E80 && cp <= 0xA4CF
            || cp >= 0xAC00 && cp <= 0xD7A3
            || cp >= 0xF900 && cp <= 0xFAFF
            || cp >= 0xFE30 && cp <= 0xFE4F
            || cp >= 0xFF00 && cp <= 0xFF60
            || cp >= 0xFFE0 && cp <= 0xFFE6
            || cp >= 0x1F300 && cp <= 0x1FAFF
            || cp >= 0x20000 && cp <= 0x3FFFD
            ? 2
            : 1;
    }

    // At most max cells, with "…" when something was cut. Control characters never get through: a name that somebody typed
    // must not move the cursor or set the window's title.
    public static string Fit(string text, int max)
    {
        var all = new StringBuilder();
        var cut = new StringBuilder();
        int used = 0,
            kept = 0;
        foreach (var rune in (text ?? "").EnumerateRunes())
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(rune.Value);
            if (category == UnicodeCategory.Control || category == UnicodeCategory.Format)
                continue;
            int w = Width(rune.Value);
            used += w;
            if (used > max)
                return max < 1 ? "" : cut.Append('…').ToString();
            all.Append(rune.ToString());
            if (used <= max - 1)
                cut.Append(rune.ToString());
            kept = used;
        }
        return all.ToString();
    }

    static int Cells(string text)
    {
        int n = 0;
        foreach (var rune in text.EnumerateRunes())
            n += Width(rune.Value);
        return n;
    }

    public static string Duration(TimeSpan t)
    {
        var parts = new List<string>();
        if (t.Days > 0)
            parts.Add(t.Days + (t.Days == 1 ? " day" : " days"));
        if (t.Hours > 0)
            parts.Add(t.Hours + " h");
        parts.Add(t.Minutes + " min");
        return string.Join(" ", parts);
    }

    // a thin line, filled and rest: green as the leaf, then amber, then red as the skin
    static (string Text, int Cells) Bar(int percent, int room, bool colour)
    {
        if (room < 4)
            return ("", 0);
        int filled = (int)Math.Round(room * percent / 100.0, MidpointRounding.AwayFromZero);
        if (!colour)
            return ("[" + new string('#', filled) + new string('-', room - filled) + "]", room + 2);
        int level =
            percent >= Full ? Skin
            : percent >= Busy ? Amber
            : Leaf;
        string rest = "\x1b[2;38;5;" + Grey + "m" + new string('─', room - filled) + Reset;
        return (Paint(new string('━', filled), level) + rest, room);
    }

    static List<string> Info(Facts f, int width, bool colour)
    {
        var lines = new List<string>();
        string Quiet(string s) => colour ? Paint(s, Grey) : s;
        void Row(string label, string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return;
            lines.Add(Quiet(label.PadRight(LabelWidth)) + Fit(value.Trim(), width - LabelWidth));
        }
        void Usage(string label, long? used, long? total)
        {
            if (used == null || total == null || total <= 0)
                return;
            int percent = SystemStats.Percent(used.Value, total.Value);
            string share = (percent + "%").PadLeft(4),
                numbers = share + "  " + SystemStats.Size(used.Value) + " of " + SystemStats.Size(total.Value);
            var bar = Bar(percent, Math.Min(BarWidth, width - LabelWidth - Cells(numbers) - 3), colour);
            string value = bar.Cells > 0 ? bar.Text + " " : "";
            string shown = Fit(numbers, width - LabelWidth - (bar.Cells > 0 ? bar.Cells + 1 : 0));
            if (colour && shown.Length > share.Length)
                shown = share + Quiet(shown.Substring(share.Length));
            lines.Add(Quiet(label.PadRight(LabelWidth)) + value + shown);
        }

        string name = Fit("Chilli Terminal", width),
            more = Fit((f.Version + "  " + f.Title).Trim(), width - Cells(name) - 2);
        lines.Add((colour ? Paint(name, Skin, true) : name) + (more.Length > 0 ? "  " + Quiet(more) : ""));
        lines.Add(Quiet(new string(colour ? '─' : '-', Math.Min(width, RuleWidth))));
        var now = f.Now;
        Row("System", f.Os);
        Row("Computer", f.Model);
        Row("Processor", now.Processor == null ? null : now.Processor + (now.Cores > 0 ? " (" + now.Cores + " cores)" : ""));
        Row("Graphics", f.Graphics);
        Usage("Memory", now.MemoryUsed, now.MemoryTotal);
        for (int i = 0; i < Math.Min(MaxDisks, now.Disks.Count); i++)
            Usage(i == 0 ? "Disk" : "", now.Disks[i].Used, now.Disks[i].Total);
        Row("Battery", now.BatteryPercent == null ? null : now.BatteryPercent + "% " + now.BatteryState);
        Row("Uptime", f.Uptime == null ? null : Duration(f.Uptime.Value));
        Row("Shell", f.Shell);
        Row("Theme", f.Theme);
        if (colour && width >= 24)
        {
            lines.Add("");
            var dots = new StringBuilder();
            for (int i = 0; i < 8; i++)
                dots.Append("\x1b[").Append(30 + i).Append("m●").Append(Reset).Append(i < 7 ? "  " : "");
            lines.Add(dots.ToString());
        }
        return lines;
    }

    // The pepper beside the facts from 60 columns on, above them when narrower, left out when even it does not fit.
    public static List<string> Render(Facts facts, int columns, bool colour)
    {
        columns = Math.Max(20, columns);
        bool beside = columns >= SideBySide;
        var info = Info(facts, beside ? columns - LogoWidth - Gap : columns, colour);
        var logo = columns >= LogoWidth ? Logo(colour) : new List<string>();
        var lines = new List<string>();
        if (!beside)
        {
            lines.AddRange(logo);
            lines.Add("");
            lines.AddRange(info);
            return lines;
        }
        int above = Math.Max(0, (info.Count - logo.Count) / 2); // the pepper stands in the middle of the facts
        for (int i = 0; i < Math.Max(logo.Count + above, info.Count); i++)
        {
            string left = i >= above && i - above < logo.Count ? logo[i - above] : new string(' ', LogoWidth);
            lines.Add((left + new string(' ', Gap) + (i < info.Count ? info[i] : "")).TrimEnd());
        }
        return lines;
    }
}
