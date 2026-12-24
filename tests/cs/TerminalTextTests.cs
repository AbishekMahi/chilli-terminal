using System;
using System.Collections.Generic;

// The text of a terminal behind chilli-cli capture and wait (app\VtText.cs).
static class TerminalTextTests
{
    static string L(VtScreen s)
    {
        return string.Join("|", s.Lines());
    }

    public static void Run(Action<string, Func<bool>> T)
    {
        T(
            "Strip removes CSI/OSC/charset, keeps text",
            () => VtText.Strip("\x1b[31mred\x1b[0m \x1b]0;title\x07ok\x1b(B!\x1b]9;9;C:\\x\x1b\\") == "red ok!"
        );
        T("Strip: CRLF and lone CR become one line break", () => VtText.Strip("a\r\nb\rc") == "a\nb\nc");
        T("Strip: U+009B in UTF-8 text is dropped, not a CSI (cannot hide text after it)", () => VtText.Strip("a\x9b" + "2Jb") == "a2Jb");
        var s = new VtScreen(20, 5);
        s.Feed("hello\r\nworld\rW");
        T("screen: CR overwrites", () => L(s) == "hello|World");
        s = new VtScreen(20, 5);
        s.Feed("abcdef\x1b[3D\x1b[K");
        T("screen: cursor left + erase to end", () => L(s) == "abc");
        s = new VtScreen(10, 3);
        s.Feed("1\r\n2\r\n3\r\n4\r\n5");
        T("screen: scrolled lines go to scrollback", () => L(s) == "1|2|3|4|5" && string.Join("|", s.Screen()) == "3|4|5");
        s = new VtScreen(10, 3);
        s.Feed("main\x1b[?1049hALT\x1b[?1049l");
        T("screen: alternate screen restores the main one", () => L(s) == "main");
        s = new VtScreen(10, 3);
        s.Feed("\x1b[2;3Hx\x1b[1;1Hy");
        T("screen: absolute cursor position", () => string.Join("|", s.Screen()) == "y|  x|");
        s = new VtScreen(6, 3);
        s.Feed("abcdefgh");
        T("screen: long line wraps", () => L(s) == "abcdef|gh");
        s = new VtScreen(10, 3);
        s.Feed("\u65e5\u672cx");
        T("screen: wide characters take two cells", () => s.CursorX == 5 && L(s) == "\u65e5\u672cx");
        s = new VtScreen(10, 3);
        s.Feed("\u0BB5\u0BA3\u0B95\u0BCD");
        T("screen: Tamil combining marks stay with their letter", () => L(s) == "\u0BB5\u0BA3\u0B95\u0BCD");
        s = new VtScreen(10, 4);
        s.Feed("a\r\nb\r\nc\r\nd\x1b[2;3r\x1b[3;1H\n");
        T("screen: scroll region scrolls only its lines", () => string.Join("|", s.Screen()) == "a|c||d");
        s = new VtScreen(10, 3);
        s.Feed("abc\x1b[1;2H\x1b[P");
        T("screen: delete char shifts left", () => L(s) == "ac");
        s = new VtScreen(10, 3);
        s.Feed("x\x1b[999;999Hy\x1b[0;0Hz");
        T("screen: out-of-range positions clamp", () => string.Join("|", s.Screen()) == "z||         y");
        s = new VtScreen(10, 3);
        s.Feed(new string('\x1b', 1000) + "[" + new string('9', 5000) + "mok");
        T("screen: huge parameters do not throw", () => L(s).EndsWith("ok"));
    }
}
