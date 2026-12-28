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
        Gap = 3,
        SideBySide = 60,
        LabelWidth = 10,
        BarWidth = 12,
        MaxDisks = 3,
        Busy = 75,
        Full = 90;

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

    // a filled part and the rest, green, then yellow, then red
    static (string Text, int Cells) Bar(int percent, int room, bool colour)
    {
        if (room < 4)
            return ("", 0);
        int filled = (int)Math.Round(room * percent / 100.0, MidpointRounding.AwayFromZero);
        string on = new string(colour ? '█' : '#', filled),
            off = new string(colour ? '░' : '-', room - filled);
        if (colour)
            on =
                "\x1b["
                + (
                    percent >= Full ? 31
                    : percent >= Busy ? 33
                    : 32
                )
                + "m"
                + on
                + "\x1b[0m\x1b[2m";
        return (colour ? on + off + "\x1b[0m" : "[" + on + off + "]", colour ? room : room + 2);
    }

    static List<string> Info(Facts f, int width, bool colour)
    {
        var lines = new List<string>();
        string Bold(string s) => colour ? "\x1b[1;38;5;160m" + s + "\x1b[0m" : s;
        void Row(string label, string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return;
            lines.Add(Bold(label.PadRight(LabelWidth)) + Fit(value.Trim(), width - LabelWidth));
        }
        void Usage(string label, long? used, long? total)
        {
            if (used == null || total == null || total <= 0)
                return;
            int percent = SystemStats.Percent(used.Value, total.Value);
            string numbers = SystemStats.Size(used.Value) + " / " + SystemStats.Size(total.Value) + " " + percent + "%";
            var bar = Bar(percent, Math.Min(BarWidth, width - LabelWidth - Cells(numbers) - 3), colour);
            string value = bar.Cells > 0 ? bar.Text + " " : "";
            lines.Add(Bold(label.PadRight(LabelWidth)) + value + Fit(numbers, width - LabelWidth - (bar.Cells > 0 ? bar.Cells + 1 : 0)));
        }

        if (!string.IsNullOrWhiteSpace(f.Title))
        {
            lines.Add(Bold(Fit(f.Title, width)));
            lines.Add(new string('-', Math.Min(width, Cells(Fit(f.Title, width)))));
        }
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
            foreach (int first in new[] { 40, 100 })
            {
                var blocks = new StringBuilder();
                for (int i = 0; i < 8; i++)
                    blocks.Append("\x1b[").Append(first + i).Append("m   ");
                lines.Add(blocks.Append("\x1b[0m").ToString());
            }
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
        for (int i = 0; i < Math.Max(logo.Count, info.Count); i++)
        {
            string left = i < logo.Count ? logo[i] : new string(' ', LogoWidth);
            lines.Add((left + new string(' ', Gap) + (i < info.Count ? info[i] : "")).TrimEnd());
        }
        return lines;
    }
}
