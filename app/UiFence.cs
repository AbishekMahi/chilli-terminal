using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

// The fence on typing into a session from the command line. The window (pipe Chilli.ui, op "fence") knows which
// sessions are asking something; the session host enforces it right before it writes, so a raw client of the host
// pipe is fenced too.
// Fails closed, for every kind of session: only a trusted window that answers known=true and asking=false allows
// input.
static class UiFence
{
    public static string PipeName(string profile)
    {
        return Os.Pipe("Chilli.ui" + (string.IsNullOrEmpty(profile) ? "" : "." + profile));
    }

    public sealed class Info
    {
        public bool Known;
        public bool Asking;
        public string Kind;

        // null = the window did not say
        public bool? Busy;
    }

    // The window's reply -> the entry for id. False = no usable answer. The entry counts as known only when both
    // known and asking are real booleans.
    public static bool Parse(string raw, int id, out Info info)
    {
        info = null;
        if (string.IsNullOrEmpty(raw))
            return false;
        try
        {
            using (var d = JsonDocument.Parse(raw))
            {
                var r = d.RootElement;
                if (r.ValueKind != JsonValueKind.Object || !r.TryGetProperty("ok", out var ok) || ok.ValueKind != JsonValueKind.True)
                    return false;
                if (
                    !r.TryGetProperty("data", out var data)
                    || data.ValueKind != JsonValueKind.Object
                    || !data.TryGetProperty("sessions", out var ss)
                    || ss.ValueKind != JsonValueKind.Array
                )
                    return false;
                foreach (var s in ss.EnumerateArray())
                {
                    if (
                        s.ValueKind != JsonValueKind.Object
                        || !s.TryGetProperty("id", out var iv)
                        || iv.ValueKind != JsonValueKind.Number
                        || !iv.TryGetInt32(out int sid)
                        || sid != id
                    )
                        continue;
                    bool hasK = s.TryGetProperty("known", out var kv),
                        hasA = s.TryGetProperty("asking", out var av);
                    bool askingBool = hasA && (av.ValueKind == JsonValueKind.True || av.ValueKind == JsonValueKind.False);
                    info = new Info
                    {
                        Asking = hasA && av.ValueKind == JsonValueKind.True,
                        Known = hasK && kv.ValueKind == JsonValueKind.True && askingBool,
                        Kind = s.TryGetProperty("kind", out var kd) && kd.ValueKind == JsonValueKind.String ? kd.GetString() : null,
                        Busy =
                            s.TryGetProperty("busy", out var bv)
                            && (bv.ValueKind == JsonValueKind.True || bv.ValueKind == JsonValueKind.False)
                                ? bv.ValueKind == JsonValueKind.True
                                : (bool?)null,
                    };
                    return true;
                }
                info = new Info(); // answered, but without this session: unknown
                return true;
            }
        }
        catch (JsonException)
        {
            return false;
        }
    }

    // Null = may type; otherwise the error code.
    public static string Decide(bool answered, Info w, int id, string whyNoAnswer, out string message)
    {
        message = null;
        if (answered && w != null && w.Asking)
        {
            message = "input is refused while session " + id + " waits for a permission prompt: answer it yourself in the window";
            return "session_asking";
        }
        if (answered && w != null && w.Known)
            return null;
        string why = answered
            ? "the Chilli window does not know session " + id
            : (string.IsNullOrEmpty(whyNoAnswer) ? "the Chilli window could not be asked" : whyNoAnswer);
        message =
            why
            + ", so nothing can confirm that it is not waiting on a permission prompt: input is refused (open Chilli 1.4.0 or newer, or type in the window yourself)";
        return "fence_unavailable";
    }

    // The whole check; call sends the request line and gives the reply line, or null and why.
    public static string Check(int id, Func<string, (string reply, string why)> call, out string message)
    {
        return Check(id, call, out message, out _);
    }

    public static string Check(int id, Func<string, (string reply, string why)> call, out string message, out bool? busy)
    {
        busy = null;
        string req = JsonSerializer.Serialize(new { op = "fence", sessions = new[] { id } });
        (string reply, string why) r;
        try
        {
            r = call(req);
        }
        catch (Exception ex)
        {
            r = (null, "the Chilli window could not be asked (" + ex.Message + ")");
        }
        Info info = null;
        bool answered = r.reply != null && Parse(r.reply, id, out info);
        if (r.reply != null && !answered)
            r.why = "the Chilli window gave no usable answer";
        if (answered && info != null)
            busy = info.Busy;
        return Decide(answered, info, id, r.why, out message);
    }

    // ---- The gate in the session host ----
    // The window's answer can be about 350 ms old. So the host also refuses while the output is still moving, looks
    // at its own screen with the page's prompt patterns, and checks again right before writing.
    public const int SettleMs = 600;
    public const string Changing = "the session output is still changing: wait a second and try again";

    // The same list as FENCE_RE in web/attention.js; a test compares them. The numbered selector rule is in Selector.
    public const string AttnPattern =
        @"Do you want to |Would you like to proceed|Ready to code\?|tell Claude what to do differently|Yes, and don't ask again|\(y\/n\)|Allow this|waiting for (?:your )?(?:input|permission|approval)|Do you trust|trust the files|Yes, proceed|Yes, I accept|Enter to confirm|Esc to cancel|Press Enter to continue|Select login method|\[Y\/n\]|\[y\/N\]|Overwrite|[Pp]assword[^\n]{0,40}:\s*$|\[sudo\] password|Enter to select|to navigate|Use this and all future MCP servers|Confirm \[Y\] Yes \[A\] Yes to All|\(yes\/no|\[Y\]\s+Yes\b|\[A\]\s+Yes to All|\[N\]\s+No\b|\(default is ""|Are you sure you want to";
    static readonly Regex SelOne = new Regex(@"^\s*[❯>]?\s*1\.\s+\S", RegexOptions.CultureInvariant);
    static readonly Regex SelTwo = new Regex(@"^\s*[❯>]?\s*2\.\s+\S", RegexOptions.CultureInvariant);
    static readonly Regex SelMarked = new Regex(@"^\s*[❯>]\s*\d+\.\s+\S", RegexOptions.CultureInvariant);
    static readonly Regex Secret = new Regex(@"password|passphrase|\bPIN\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    // A numbered selector: a marker (❯ or >) in front of any numbered option, or a "1. x" row with a "2. y" row below
    // it. The same rule as fenceSelector in web/attention.js.
    public static bool Selector(IList<string> rows)
    {
        if (rows == null)
            return false;
        for (int i = 0; i < rows.Count; i++)
        {
            string r = rows[i] ?? "";
            if (SelMarked.IsMatch(r))
                return true;
            if (SelOne.IsMatch(r))
                for (int k = i + 1; k < rows.Count; k++)
                    if (SelTwo.IsMatch(rows[k] ?? ""))
                        return true;
        }
        return false;
    }

    // A password, passphrase or PIN question on the last non-empty row. The same rule as fenceSecret in web/attention.js,
    // which also checks the row of the cursor.
    public static bool SecretNearInput(IList<string> rows)
    {
        if (rows == null)
            return false;
        for (int i = rows.Count - 1; i >= 0; i--)
        {
            string r = rows[i] ?? "";
            if (r.Trim().Length == 0)
                continue;
            return Secret.IsMatch(r);
        }
        return false;
    }

    // Null = fine; otherwise the message, with its code.
    public const int MaxKeys = 8,
        MaxText = 4096;

    public static string CheckInput(string text, int keys, string composed, out string code)
    {
        code = "bad_request";
        if (keys > MaxKeys)
            return "at most " + MaxKeys + " keys per send";
        if (Encoding.UTF8.GetByteCount(text ?? "") > MaxText)
        {
            code = "too_large";
            return "text is limited to " + MaxText + " bytes per send";
        }
        string t = text ?? "";
        for (int i = 0; i < t.Length; i++)
        {
            char c = t[i];
            bool trailingEnter = (c == '\r' || c == '\n') && i == t.Length - 1;
            if ((char.IsControl(c) && !trailingEnter) || c == '\u2028' || c == '\u2029')
                return "text may not contain control characters (use --keys / --enter)";
        }
        int enters = 0;
        foreach (char c in composed ?? "")
            if (c == '\r' || c == '\n')
                enters++;
        if (enters > 1 || (enters == 1 && !(composed.EndsWith("\r") || composed.EndsWith("\n"))))
            return "one Enter per send, and only at the end: send the next line after checking the result";
        return null;
    }

    const int ShortLength = 40;

    public static string Short(string s)
    {
        if (s == null)
            return "";
        var sb = new StringBuilder();
        foreach (char c in s)
        {
            if (sb.Length >= ShortLength)
                break;
            sb.Append(char.IsControl(c) ? '?' : c);
        }
        return sb.ToString();
    }

    static readonly Regex Attn = new Regex(AttnPattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // The whole screen, each row alone and joined with the next one, because a prompt can wrap. The page checks fewer
    // lines; refusing too often is the safe mistake.
    public static bool ScreenAsks(IList<string> screen)
    {
        if (screen == null)
            return false;
        if (Selector(screen) || SecretNearInput(screen))
            return true;
        for (int i = 0; i < screen.Count; i++)
        {
            string a = screen[i] ?? "";
            if (Attn.IsMatch(a))
                return true;
            if (i + 1 < screen.Count)
            {
                string b = screen[i + 1] ?? "";
                if (Attn.IsMatch(a + b) || Attn.IsMatch(a.TrimEnd() + " " + b.TrimStart()))
                    return true;
            }
        }
        return false;
    }

    // snap: characters of output so far, time of the last output, and whether output still waits. screen: the
    // rendered rows. window: the window's fence answer (code null = allowed). Null = may write now; otherwise the
    // error code.
    public static string HostGate(
        Func<(long total, DateTime last, bool busy)> snap,
        Func<IList<string>> screen,
        Func<(string code, string message)> window,
        Func<DateTime> now,
        out string message
    )
    {
        return HostGate(
            snap,
            screen,
            () =>
            {
                var w = window();
                return (w.code, w.message, (bool?)false);
            },
            () => new Prev(),
            false,
            now,
            out message
        );
    }

    // What was typed into this session before.
    public sealed class Prev
    {
        // the terminal has not taken all earlier input yet
        public bool Queued;

        // time and output total of the last write with an Enter; null once the session was seen idle again
        public DateTime? EnterAt;
        public long EnterTotal;

        // the last time the window typed, and how often it did
        public DateTime WindowAt = DateTime.MinValue;
        public long Seq;

        // the window typed text without an Enter or Ctrl+C after it
        public bool Unsent;
    }

    public const string WindowTyping = "someone is typing in the window: wait until the session is idle";
    public const string Unsent =
        "text typed in the window has not been sent yet (no Enter): input waits until the owner presses Enter or Ctrl+C there";

    // Does this window input leave unsent text? Null = no change (only escape sequences); true = text after the last
    // Enter or Ctrl+C.
    public static bool? UnsentAfter(string text)
    {
        if (string.IsNullOrEmpty(text))
            return null;
        string t = Regex.Replace(text, @"\x1b\[[0-9;?<>=]*[ -/]*[@-~]|\x1bO.|\x1b.", "");
        int cut = Math.Max(Math.Max(t.LastIndexOf('\r'), t.LastIndexOf('\n')), t.LastIndexOf('\x03'));
        if (cut >= 0)
            return t.Length - 1 > cut && HasText(t.Substring(cut + 1));
        return HasText(t) ? true : (bool?)null;
    }

    // True only when the whole input is automatic answers of the terminal: cursor position, device attributes,
    // status, focus, mouse, window size and OSC replies.
    static readonly Regex Replies = new Regex(
        @"^(?:\x1b\[\d+;\d+R|\x1b\[[?>]?[\d;]*c|\x1b\[\d*n|\x1b\[[IO]|\x1b\[<[\d;]+[Mm]|\x1b\[[\d;]+t|\x1b\][^\x07\x1b]*(?:\x07|\x1b\\))+$",
        RegexOptions.CultureInvariant
    );

    public static bool TerminalReply(string text)
    {
        return !string.IsNullOrEmpty(text) && Replies.IsMatch(text);
    }

    static bool HasText(string s)
    {
        foreach (char c in s)
            if (!char.IsControl(c) || c == '\t')
                return true;
        foreach (char c in s)
            if (c == '\b' || c == '\x7f')
                return true;
        return false;
    }

    public const int WindowQuietMs = 5000;
    public const string Pending = "the previous send is still being processed: wait until the session is idle";
    public const int IdleQuietMs = 1500,
        IdleQuietFallbackMs = 3000;

    // The prompt styles of Chilli (PromptStyle.cs), exactly: each has a non-breaking space before its last sign, which the output
    // of programs does not. Clean: "folder (branch) ›". Arrows: from the system sign to the tick or cross and the arrow. Two
    // lines: the second one only.
    const string Styled =
        @"(?:~|/|…|[A-Za-z]:|\\\\)(?:[^\u00a0]{0,160}[^\u00a0 ])?\u00a0›|[\uf179\uf17a\uf17c] [^\u00a0]{1,300}(?:✓|✗(?: -?\d{1,10})?)\u00a0\ue0b0|╰─\u00a0❯";

    // The prompt of the shells of macOS has blanks: "you@mac folder %", "mac:folder you$". A bare "50 %" is not one.
    static readonly string Prompt =
        "(?:"
        + Styled
        + "|"
        + (
            Os.Mac
                ? @"PS [^>]*>|\S*[$#]|(?!\d+(?:\.\d+)?%$)\S*%|\S+❯|\S+@\S+ \S.{0,200} [%#$]|\S+:\S.{0,200} \S+[$#])"
                : @"PS [^>]*>|[A-Za-z]:\\[^>]*>|\S*[$#])"
        );

    // An idle shell prompt, or the empty input box of Claude.
    static readonly Regex IdleRow = new Regex("^" + Prompt + @"$|^[│|]?\s*>\s*[│|]?$", RegexOptions.CultureInvariant);

    // rows from the bottom that may hold the empty input box
    const int IdleRows = 6;
    static readonly Regex EmptyInput = new Regex(@"^[│|]\s*>\s*[│|]?$|^>\s*$");

    // Used only when the window cannot say whether the session is busy.
    public static bool ScreenIdle(IList<string> screen)
    {
        if (screen == null)
            return false;
        int seen = 0;
        for (int i = screen.Count - 1; i >= 0 && seen < IdleRows; i--)
        {
            string r = (screen[i] ?? "").Trim();
            if (r.Length == 0)
                continue;
            seen++;
            if (seen == 1 && IdleRow.IsMatch(r))
                return true;
            if (EmptyInput.IsMatch(r))
                return true;
        }
        return false;
    }

    // After the window typed, the last non-empty row must itself be an empty prompt: a shell prompt with nothing
    // after it, or the empty input row of Claude between two border rows with only hint text below. A bare ">"
    // elsewhere proves nothing.
    static readonly Regex ShellIdle = new Regex("^" + Prompt + "$", RegexOptions.CultureInvariant);
    static readonly Regex BoxInput = new Regex(@"^[│|]?\s*>\s*[│|]?$", RegexOptions.CultureInvariant);
    static readonly Regex Border = new Regex(@"^[╭╰┌└]?[─━-]{3,}[╮╯┐┘]?$", RegexOptions.CultureInvariant);

    // the input row of Claude is at most this far above the last row
    const int BoxRows = 4;

    public static bool ScreenIdleStrict(IList<string> screen)
    {
        if (screen == null)
            return false;
        var rows = new List<string>();
        foreach (var x in screen)
            rows.Add((x ?? "").Trim());
        int last = rows.Count - 1;
        while (last >= 0 && rows[last].Length == 0)
            last--;
        if (last < 0)
            return false;
        if (ShellIdle.IsMatch(rows[last]))
            return true;
        for (int i = last; i >= 1 && i >= last - BoxRows; i--)
        {
            if (!BoxInput.IsMatch(rows[i]))
                continue;
            if (i + 1 > last || !Border.IsMatch(rows[i + 1]) || !Border.IsMatch(rows[i - 1]))
                return false;
            for (int k = i + 2; k <= last; k++)
                if (ShellIdle.IsMatch(rows[k]) || rows[k].IndexOf('>') >= 0 || BoxInput.IsMatch(rows[k]))
                    return false;
            return true;
        }
        return false;
    }

    // interruptOnly: the write is exactly Ctrl+C. It may interrupt a running command, but every other rule still
    // holds.
    public static string HostGate(
        Func<(long total, DateTime last, bool busy)> snap,
        Func<IList<string>> screen,
        Func<(string code, string message, bool? busy)> window,
        Func<Prev> prev,
        bool interruptOnly,
        Func<DateTime> now,
        out string message
    )
    {
        message = null;
        var s0 = snap();
        if (s0.busy || (now() - s0.last).TotalMilliseconds < SettleMs)
            return Unavailable(Changing, out message);
        var p = prev() ?? new Prev { Queued = true }; // unknown: refuse
        if (p.Queued)
            return Unavailable(Pending, out message);
        if (p.Unsent)
            return Unavailable(Unsent, out message);
        var rows = screen();
        if (ScreenAsks(rows))
        {
            message = "input is refused: the session's screen shows a permission prompt or question: answer it yourself in the window";
            return "session_asking";
        }
        var w = window();
        if (w.code != null)
        {
            message = w.message;
            return w.code;
        }
        // The window's busy is only a hint: true refuses, false only shortens the quiet time below. The idle prompt
        // on the host's own screen is always required.
        if (w.busy == true && !interruptOnly)
            return Unavailable(Pending, out message);
        // After the window typed, a send needs quiet and an empty prompt, so it can never add to or submit half-typed
        // input.
        if (
            !interruptOnly
            && p.WindowAt != DateTime.MinValue
            && ((now() - p.WindowAt).TotalMilliseconds < WindowQuietMs || !ScreenIdleStrict(rows))
        )
            return Unavailable(WindowTyping, out message);
        if (p.EnterAt != null && !interruptOnly)
        {
            bool changed = s0.total != p.EnterTotal;
            double quiet = (now() - s0.last).TotalMilliseconds;
            bool idle = w.busy != true && changed && quiet >= (w.busy == false ? IdleQuietMs : IdleQuietFallbackMs) && ScreenIdle(rows);
            if (!idle)
                return Unavailable(Pending, out message);
        }
        var s1 = snap();
        if (s1.busy || s1.total != s0.total)
            return Unavailable(Changing, out message);
        return null;
    }

    static string Unavailable(string why, out string message)
    {
        message = why;
        return "fence_unavailable";
    }

    // What the window and the command line typed into one session. The window never waits for a command-line send: it
    // takes only writeLock and state, not sendLock, which a send holds while it asks the window. The send checks the
    // window's counter again under writeLock, so the two cannot mix.
    public sealed class SendGuard
    {
        readonly object sendLock = new object(),
            writeLock = new object(),
            state = new object();
        long winSeq;
        DateTime winAt = DateTime.MinValue;
        DateTime? enterAt;
        long enterTotal;
        bool enterByWindow,
            unsent;

        public SendGuard(DateTime created)
        {
            // the first command-line send waits until the new session is idle
            enterAt = created;
        }

        public void WindowInput(string text, Func<long> outTotal, DateTime now, Action write)
        {
            bool enter = text != null && (text.IndexOf('\r') >= 0 || text.IndexOf('\n') >= 0);
            lock (writeLock)
            {
                lock (state)
                {
                    winSeq++;
                    // automatic answers of the terminal are not someone typing
                    if (!TerminalReply(text))
                    {
                        winAt = now;
                        if (enter)
                        {
                            enterAt = now;
                            enterTotal = outTotal();
                            enterByWindow = true;
                        }
                        var u = UnsentAfter(text);
                        if (u != null)
                            unsent = u.Value;
                    }
                }
                write();
            }
        }

        public Prev Snapshot(bool queued)
        {
            lock (state)
                return new Prev
                {
                    Queued = queued,
                    EnterAt = enterAt,
                    EnterTotal = enterTotal,
                    WindowAt = winAt,
                    Seq = winSeq,
                    Unsent = unsent,
                };
        }

        public delegate string Gate(Prev p, out string message);

        // One command-line send: the gate may wait for the window; then check again and write in one step.
        public string CliSend(
            Func<bool> queued,
            Gate gate,
            Func<long> outTotal,
            bool hasEnter,
            bool interruptOnly,
            Func<DateTime> now,
            Func<bool> write,
            out string message
        )
        {
            lock (sendLock)
            {
                var p = Snapshot(queued());
                string code = gate(p, out message);
                if (code != null)
                    return code;
                lock (writeLock)
                {
                    lock (state)
                    {
                        if (unsent)
                            return Unavailable(Unsent, out message);
                        if (winSeq != p.Seq || enterAt != p.EnterAt || enterTotal != p.EnterTotal)
                            return Unavailable(WindowTyping, out message);
                    }
                    long before = outTotal();
                    if (!write())
                    {
                        message = "the input was not queued (the session's input queue is full or it has ended)";
                        return "write_failed";
                    }
                    lock (state)
                    {
                        if (hasEnter)
                        {
                            enterAt = now();
                            enterTotal = before;
                            enterByWindow = false;
                        }
                        else if (!interruptOnly && !enterByWindow)
                            enterAt = null; // what the window's typing set stays
                    }
                }
                message = null;
                return null;
            }
        }
    }

    const int MaxReply = 256 * 1024;

    // Over the real pipe; PipeCall checks that the other side is the Chilli next to this program.
    public static string Ask(string pipe, int id, int connectMs, int replyMs, out string message)
    {
        return Ask(pipe, id, connectMs, replyMs, out message, out _);
    }

    public static string Ask(string pipe, int id, int connectMs, int replyMs, out string message, out bool? busy)
    {
        return Check(
            id,
            req =>
            {
                string s = PipeCall.Exchange(pipe, req, connectMs, replyMs, MaxReply, true, out var fail, out string detail);
                if (s != null)
                    return (s, null);
                switch (fail)
                {
                    case PipeCall.Fail.Missing:
                        return (null, "the Chilli window is not running");
                    case PipeCall.Fail.NotMine:
                    case PipeCall.Fail.Untrusted:
                        return (null, "the window pipe is not served by Chilli (" + detail + ")");
                    case PipeCall.Fail.Busy:
                    case PipeCall.Fail.Timeout:
                        return (null, "the Chilli window did not answer in time");
                    default:
                        return (null, "the Chilli window could not be asked (" + fail + ")");
                }
            },
            out message,
            out busy
        );
    }
}
