using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

// The pipe through which an agent looks at the preview (docs/BROWSER-AGENT-API.txt): one JSON line in, one out. Only
// this user can open it.
// Every call checks the switch, which is off by default and which no call can change; clicking and typing has its own. A call
// leaves one line in the log preview-agent.log without content or URLs. Scripts, cookies and the content of requests exist only
// in an incognito tab that an agent opened itself (app/PreviewLab.cs).
partial class MainForm
{
    static string PreviewPipeName => Os.Pipe(Profile.Name.Length == 0 ? "Chilli.preview" : "Chilli.preview." + Profile.Name);
    bool pvPipeStarted;
    const int PvMaxRequest = 2 * 1024 * 1024, // scripts and saved storage
        PvRequestMs = 3000,
        PvCallMs = 45000,
        PvNavigateMs = 20000,
        PvAuditMax = 256 * 1024;

    // Started with the window, so that an agent gets an answer and the user a question also before the first preview.
    void PvStartPipe()
    {
        if (pvPipeStarted)
            return;
        pvPipeStarted = true;
        new Thread(() =>
        {
            // The next listener exists before this call is answered, so calls right after each other always find the
            // pipe. Calls are answered one at a time.
            NamedPipeServerStream next = null;
            while (!closing)
            {
                var srv = next;
                next = null;
                try
                {
                    if (srv == null)
                        srv = PvPipeServer();
                    srv.WaitForConnection();
                    try
                    {
                        next = PvPipeServer();
                    }
                    catch { }
                    string line = ReadLineCapped(srv, PvMaxRequest, PvRequestMs);
                    string reply = line == null ? Err("bad request") : Dispatch(line, UiAgentClient.PidOf(srv));
                    var b = Encoding.UTF8.GetBytes(reply + "\n");
                    // a program that does not read its answer must not hold up the others
                    if (srv.WriteAsync(b, 0, b.Length).Wait(PvRequestMs))
                    {
                        var used = srv;
                        Task.Run(() => PvDrain(used)).Wait(PvRequestMs);
                    }
                }
                catch
                {
                    Thread.Sleep(200);
                }
                finally
                {
                    try
                    {
                        srv?.Dispose();
                    }
                    catch { }
                }
            }
        })
        {
            IsBackground = true,
            Name = "preview-agent",
        }.Start();
    }

    static void PvDrain(NamedPipeServerStream pipe)
    {
        try
        {
            pipe.WaitForPipeDrain();
        }
        catch { } // the other side has gone
    }

    // For this user only, with a second instance for the next listener.
    static NamedPipeServerStream PvPipeServer()
    {
        var ps = new PipeSecurity();
        ps.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User, PipeAccessRights.FullControl, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(
            PreviewPipeName,
            PipeDirection.InOut,
            2,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            0,
            0,
            ps
        );
    }

    static string ReadLineCapped(Stream s, int max, int ms)
    {
        var buf = new MemoryStream();
        var one = new byte[4096];
        var deadline = DateTime.UtcNow.AddMilliseconds(ms);
        while (buf.Length <= max)
        {
            var t = s.ReadAsync(one, 0, one.Length);
            int left = (int)(deadline - DateTime.UtcNow).TotalMilliseconds;
            if (left <= 0 || !t.Wait(left))
                return null;
            int n = t.Result;
            if (n <= 0)
                break;
            int nl = Array.IndexOf(one, (byte)'\n', 0, n);
            buf.Write(one, 0, nl >= 0 ? nl : n);
            if (nl >= 0)
                break;
        }
        if (buf.Length > max)
            return null;
        return Encoding.UTF8.GetString(buf.ToArray());
    }

    // code: a word for programs (chilli-cli turns it into an exit code)
    static string Err(string why, string code = "failed")
    {
        return JsonSerializer.Serialize(
            new
            {
                ok = false,
                error = why,
                code,
            }
        );
    }

    // Runs on the thread of the pipe; the work itself runs on the window thread.
    // pid: the calling program. The session it runs in decides which preview it gets.
    string Dispatch(string line, int pid)
    {
        string t = "";
        JsonElement r;
        try
        {
            using (var d = JsonDocument.Parse(line))
                r = d.RootElement.Clone();
            t = r.TryGetProperty("t", out var tv) && tv.ValueKind == JsonValueKind.String ? tv.GetString() : "";
        }
        catch
        {
            return Err("bad request");
        }
        if (Array.IndexOf(LookCalls, t) < 0 && Array.IndexOf(ActCalls, t) < 0 && Array.IndexOf(LabCalls, t) < 0)
        {
            PvAudit("other", "refused (unknown call)");
            return Err("unknown call");
        }
        int caller = pid > 0 ? UiCallerSession(pid) : 0;
        if (caller == 0) // it left its parents: its key says where it was started
            caller = keys.Of(Str(r, "sessionKey"));
        var tcs = new TaskCompletionSource<string>();
        try
        {
            BeginInvoke(
                new Action(async () =>
                {
                    try
                    {
                        tcs.TrySetResult(await PvAgentRoute(t, r, caller));
                    }
                    catch (Exception ex)
                    {
                        tcs.TrySetResult(Err(ex.Message));
                    }
                })
            );
        }
        catch
        {
            return Err("window not ready", "window_busy");
        }
        return tcs.Task.Wait(PvCallMs) ? tcs.Task.Result : Err("timed out", "timeout");
    }

    const string AgentOff =
            "Agent access to the preview is off. The owner can turn it on in the preview pane (or \"preview\": {\"allowAgent\": true} in config.json).",
        ActOff = "Agents may look at the preview but not click or type in it.",
        WebOff = "Agents may not use websites in the preview yet. The owner can allow the whole browser for this session.";

    // Sessions of "chilli-cli new" get no key. Their programs are found by their parents once the shell is known.
    bool PvKeyed(int id)
    {
        return keys.Has(id) || id >= 1000000 && sessPid.ContainsKey(id);
    }

    // Picks the preview of the call: a program in a session gets that session's, never another one's.
    async Task<string> PvAgentRoute(string t, JsonElement r, int caller)
    {
        int asked = r.TryGetProperty("session", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int x) ? x : 0;
        int id = PreviewTarget.Pick(
            caller,
            asked,
            pvOnScreen,
            t == "preview.tab" || Array.IndexOf(ActCalls, t) >= 0 || Array.IndexOf(LabCalls, t) >= 0,
            s => sessPid.ContainsKey(s) || PvPane(s) != null,
            PvKeyed,
            out string why
        );
        if (id == 0)
        {
            PvAudit(t, "refused (session)");
            return Err(why, "refused");
        }
        if (PvHeld(id) && t != "preview.handover")
        {
            PvAudit(t, "refused (the user has the page) session " + id);
            return Err(HeldText, "paused");
        }
        // the page knows the tabs of the last time; it tells them when it is asked for the first time
        if (PvPane(id) == null && pvYes.Web(id) && pvTabsAsked.Add(id))
            await PvAskPage(
                id,
                ask => new
                {
                    ev = "agentTab",
                    id = ask,
                    what = "list",
                }
            );
        var pane = PvPane(id);
        bool signed = pane?.PvSignedIn ?? PvKeep;
        bool opens = t == "preview.open",
            website = pane != null && pane.ShowsWebsite,
            toWeb =
                opens
                && r.TryGetProperty("url", out var uv)
                && uv.ValueKind == JsonValueKind.String
                && PreviewUrl.IsWebsite(uv.GetString(), PvAllowHosts());
        if (t == "preview.tabs" || t == "preview.tab")
            return await PvAgentTabs(t, r, id, caller);
        // An agent that waits for the user only hears whether they are done, whatever tab they have in front by then.
        if (
            t == "preview.handover"
            && r.TryGetProperty("wait", out var hw)
            && hw.ValueKind == JsonValueKind.True
            && !(r.TryGetProperty("end", out var he) && he.ValueKind == JsonValueKind.True)
            && (PvHeld(id) || pvHoldSaid.ContainsKey(id))
        )
            return await PvHandover(r, id, false);
        if ((toWeb || website) && !PvWebSafe)
        {
            PvAudit(t, "refused (macOS too old) session " + id);
            return Err("Agents can use websites from macOS 14 on. Pages of this Mac work.", "refused");
        }
        // also an open that would end the website which the user has there
        if ((toWeb || website) && !pvYes.Web(id))
        {
            PvAudit(t, "refused (website) session " + id);
            return Err(WebOff + PvAskOwner(caller, "web"), "disabled");
        }
        // Another kind of page ends the one that is shown. Sign-ins of the user are not lost that way.
        if (opens && toWeb && pane != null && !website && signed)
        {
            PvAudit(t, "refused (signed in) session " + id);
            return Err("The tab in front is signed in. Open the website in a new one: chilli-cli preview tab new URL", "refused");
        }
        bool may =
            toWeb ? true
            : opens && website ? pane.PvAgentMayOpen(false)
            : pane?.PvAgentAllowed ?? (pvYes.Sees(id) && !signed);
        if (!may)
        {
            PvAudit(t, (signed ? "refused (signed in)" : "refused (switch off)") + " session " + id);
            return Err((signed ? SignedInOff : AgentOff) + PvAskOwner(caller, "see"), "disabled");
        }
        if (opens)
            pane = PvPaneOrNew(id);
        if (pane != null)
            return await pane.AgentCall(t, r, caller);
        PvAudit(t, "no preview");
        return t == "preview.state"
            ? JsonSerializer.Serialize(
                new
                {
                    ok = true,
                    session = id,
                    open = false,
                }
            )
            : Err("no preview is open in session " + id + " (open one first)", "not_open");
    }

    readonly Dictionary<string, long> pvAsked = new Dictionary<string, long>();
    const int AskAgainMs = 10 * 60 * 1000;

    // An agent in a session needs the switch: the user finds a card in "Needs you", at most every ten minutes for each session.
    // Only the user's click on it changes anything.
    // what: see, act or web, each more than the one before
    string PvAskOwner(int caller, string what)
    {
        if (caller <= 0)
            return "";
        string key = caller + what;
        long now = Environment.TickCount64;
        if (!pvAsked.TryGetValue(key, out long last) || now - last >= AskAgainMs)
        {
            pvAsked[key] = now;
            PvPost(
                new
                {
                    ev = "agentAsk",
                    act = what != "see",
                    web = what == "web",
                },
                caller
            );
        }
        return " Chilli asks the owner now (\"Needs you\" in the title bar). Tell them, and try again when they allowed it.";
    }

    const string SignedInOff =
        "Agent access is off while the preview is signed in. The owner can allow it in the preview pane for as long as this preview stays open. Or open the page without the sign-ins: chilli-cli preview tab new URL --incognito.";

    readonly HashSet<int> pvTabsAsked = new HashSet<int>();

    static readonly string[] LookCalls =
    {
        "preview.state",
        "preview.open",
        "preview.reload",
        "preview.screenshot",
        "preview.console",
        "preview.network",
        "preview.text",
        "preview.tabs",
        "preview.tab",
        "preview.wait",
        "preview.verify",
        "preview.locate",
        "preview.pdf",
        "preview.video",
        "preview.trace",
        "preview.audit",
        "preview.steps",
        "preview.downloads",
    };

    // only in an incognito tab of an agent
    static readonly string[] LabCalls =
    {
        "preview.eval",
        "preview.cookies",
        "preview.storage",
        "preview.saved",
        "preview.route",
        "preview.request",
        "preview.online",
        "preview.permission",
        "preview.auth",
        "preview.headers",
        "preview.record",
    };

    static readonly string[] ActCalls =
    {
        "preview.say",
        "preview.handover",
        "preview.fill",
        "preview.check",
        "preview.upload",
        "preview.drop",
        "preview.mouse",
        "preview.hold",
        "preview.dialog",
        "preview.highlight",
        "preview.emulate",
        "preview.full",
        "preview.pick",
        "preview.close",
        "preview.click",
        "preview.type",
        "preview.key",
        "preview.scroll",
        "preview.back",
        "preview.forward",
        "preview.hover",
        "preview.select",
        "preview.drag",
        "preview.size",
    };

    // ---- Tabs and sizes: the page of Chilli has them, so it is asked and answers with the op "agentTab" ----

    // The answer, or null when the window did not give one in time.
    async Task<JsonElement?> PvAskPage(int session, Func<int, object> question)
    {
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        int ask = ++pvTabAsk;
        pvTabAsks[ask] = tcs;
        PvPost(question(ask), session);
        if (await Task.WhenAny(tcs.Task, Task.Delay(TabAskMs)) == tcs.Task)
            return tcs.Task.Result;
        pvTabAsks.Remove(ask);
        return null;
    }

    readonly Dictionary<int, TaskCompletionSource<JsonElement>> pvTabAsks = new Dictionary<int, TaskCompletionSource<JsonElement>>();
    int pvTabAsk;
    const int TabAskMs = 5000;

    void PvTabsAnswer(int session, JsonElement r)
    {
        int id = r.TryGetProperty("id", out var v) && v.TryGetInt32(out int n) ? n : 0;
        if (pvTabAsks.Remove(id, out var tcs))
            tcs.TrySetResult(r.Clone());
    }

    async Task<string> PvAgentTabs(string t, JsonElement r, int id, int caller)
    {
        string Do = r.TryGetProperty("do", out var dv) && dv.ValueKind == JsonValueKind.String ? dv.GetString() : "";
        int tab = r.TryGetProperty("tab", out var tv) && tv.ValueKind == JsonValueKind.Number && tv.TryGetInt32(out int n) ? n : 0;
        string url = r.TryGetProperty("url", out var uv) && uv.ValueKind == JsonValueKind.String ? uv.GetString() : "",
            context = r.TryGetProperty("context", out var cv) && cv.ValueKind == JsonValueKind.String ? cv.GetString() : "";
        bool secret = r.TryGetProperty("incognito", out var iv) && iv.ValueKind == JsonValueKind.True;
        if (context.Length > 60 || context.StartsWith('~'))
            return Err("context: a name of up to 60 characters");
        if (t == "preview.tabs")
            Do = "list";
        else if (Do != "new" && Do != "pick" && Do != "close")
            return Err("do: new, pick or close");
        // the tabs belong to the whole browser
        if (!pvYes.Web(id))
        {
            PvAudit(t, "refused (switch off) session " + id);
            return Err(WebOff + PvAskOwner(caller, "web"), "disabled");
        }
        // a tab that agents may not see is not closed by them either: its sign-ins would be lost
        if (Do == "close" && PvPane(id, tab) is PreviewPane p && !p.PvAgentAllowed)
        {
            PvAudit(t, "refused (signed in) session " + id);
            return Err("This tab is signed in, so only the owner closes it.", "refused");
        }
        int hold0 = pvHoldGen;
        var answer = await PvAskPage(
            id,
            ask => new
            {
                ev = "agentTab",
                id = ask,
                what = Do,
                n = tab,
                secret,
                lab = secret,
            }
        );
        if (answer == null)
            return Err("the window did not answer", "window_busy");
        if (pvHoldGen != hold0)
            return Err(HeldText, "paused");
        var a = answer.Value;
        string why = a.TryGetProperty("why", out var wv) && wv.ValueKind == JsonValueKind.String ? wv.GetString() : "";
        if (why.Length > 0)
        {
            PvAudit(t, "failed session " + id);
            return Err(why);
        }
        if (!pvYes.Web(id))
            return Err("Access to the preview was turned off.", "disabled");
        int front = a.TryGetProperty("front", out var fv) && fv.TryGetInt32(out int fn) && fn > 0 ? fn : 1;
        pvFront[id] = front;
        if (Do == "new" && secret)
        {
            var made = PvPaneOrNew(id, front);
            made.PvMakeSecret(context, true);
            if (!made.Lab)
                return Err("the incognito tab could not be made");
        }
        PvAudit(t, (secret ? "ok (incognito) session " : "ok session ") + id);
        if (Do == "new" && url.Length > 0)
            using (
                var d = JsonDocument.Parse(
                    JsonSerializer.Serialize(
                        new
                        {
                            t = "preview.open",
                            url,
                            session = id,
                        }
                    )
                )
            )
                return await PvAgentRoute("preview.open", d.RootElement.Clone(), caller);
        var list = new List<object>();
        if (a.TryGetProperty("tabs", out var ts) && ts.ValueKind == JsonValueKind.Array)
            foreach (var x in ts.EnumerateArray())
                if (x.TryGetInt32(out int k))
                {
                    var pane = PvPane(id, k);
                    var (u, title) = pane?.AgentTab() ?? ("", "");
                    list.Add(
                        new
                        {
                            tab = k,
                            front = k == front,
                            url = u,
                            title,
                            incognito = pane != null && pane.Secret,
                            yours = pane != null && pane.Lab,
                        }
                    );
                }
        return JsonSerializer.Serialize(
            new
            {
                ok = true,
                session = id,
                tabs = list,
            }
        );
    }

    static readonly object auditLock = new object();
    const int MaxRefusedLines = 30; // in a minute, so that refused calls cannot push the rest out of the log
    static long auditMinute;
    static int auditRefused;

    static void PvAudit(string call, string result)
    {
        try
        {
            string d = Path.Combine(Profile.LocalDir, "logs");
            Directory.CreateDirectory(d);
            string f = Path.Combine(d, "preview-agent.log");
            lock (auditLock)
            {
                if (result.StartsWith("refused", StringComparison.Ordinal))
                {
                    long minute = Environment.TickCount64 / 60000;
                    if (minute != auditMinute)
                        auditRefused = 0;
                    auditMinute = minute;
                    if (++auditRefused > MaxRefusedLines)
                        return;
                }
                var fi = new FileInfo(f);
                if (fi.Exists && fi.Length > PvAuditMax)
                    File.Move(f, f + ".1", true);
                File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss") + " " + call + " " + result + "\r\n");
            }
        }
        catch { }
    }

    sealed partial class PreviewPane
    {
        // What the page of Chilli shows in place of a page that did not open, in words for a program.
        string PvHttpError()
        {
            return pvHttp > 0 ? "the server answered with error " + pvHttp : "";
        }

        string PvAgentError(string none = "")
        {
            return pvFail.Length > 0 ? PreviewFail.ForAgent(pvFail)
                : pvLastError.Length > 0 ? pvLastError
                : none;
        }

        void PvAudit(string call, string result)
        {
            MainForm.PvAudit(call, result + " session " + Session);
        }

        // Address and title for the list of the tabs; nothing of a page that agents may not see.
        public (string Url, string Title) AgentTab()
        {
            if (!PvAgentAllowed || PvAgentLeaving || !PvAgentMayRead())
                return ("(hidden: not readable by Claude)", "");
            if (pcore != null)
                return (pcore.Source ?? "", TextClean.Clean(pcore.DocumentTitle, 300));
            return (pvSleepUrl == null || PvAgentCheck(pvSleepUrl).Ok ? pvSleepUrl ?? "" : "(hidden: not readable by Claude)", "");
        }

        // A page that nobody looks at would be paused in the middle of loading, so these calls keep it awake until they end.
        const int InPageMs = 700; // a page that is loaded has begun by then
        static readonly string[] LoadCalls = { "preview.open", "preview.reload", "preview.back", "preview.forward", "preview.wait" };

        public async Task<string> AgentCall(string t, JsonElement r, int caller)
        {
            long at = Environment.TickCount64;
            var names = await PvStepNames(t, r);
            string res = await PvAgentKept(t, r, caller);
            PvStepKeep(t, r, res, names);
            if (pvTrace != null && PvAgentAllowed)
                await PvTraceStep(t, r, res, Environment.TickCount64 - at);
            return res;
        }

        async Task<string> PvAgentKept(string t, JsonElement r, int caller)
        {
            if (Array.IndexOf(LoadCalls, t) < 0)
                return await PvAgentCall(t, r, caller);
            PvUseBegin();
            try
            {
                return await PvAgentCall(t, r, caller);
            }
            finally
            {
                PvUseEnd();
            }
        }

        static readonly string[] ConsoleLevels = { "debug", "info", "warn", "error" };
        long pvConsFrom; // an agent cleared the list for itself; the panel of the user keeps it

        const int WaitAgainMs = 400,
            LayoutMs = 300;

        async Task<string> PvAgentSize(string size, int w, int h)
        {
            if (pcore == null)
                return Err("no preview is open", "not_open");
            if (Array.IndexOf(new[] { "fit", "phone", "tablet", "desktop", "custom" }, size) < 0)
                return Err("size: fit, phone, tablet, desktop or custom");
            if (size == "custom" && (w < 200 || w > 3840 || h < 200 || h > 3840))
                return Err("w and h: 200 to 3840");
            var a = await f.PvAskPage(
                Session,
                ask => new
                {
                    ev = "agentTab",
                    id = ask,
                    what = "size",
                    size,
                    w,
                    h,
                }
            );
            if (a == null)
                return Err("the window did not answer", "window_busy");
            int N(string k)
            {
                return a.Value.TryGetProperty(k, out var v) && v.TryGetInt32(out int n) ? n : 0;
            }
            await Task.Delay(LayoutMs);
            if (pcore == null || !PvAgentMayAct)
                return Err("Access to the preview was turned off.", "disabled");
            var now = PvAgentSized(N("w"), N("h"));
            return JsonSerializer.Serialize(
                new
                {
                    ok = true,
                    size,
                    width = now.W,
                    height = now.H,
                    shown = now.Shown,
                }
            );
        }

        // Says only whether the words are there. The page may change meanwhile, so each look asks again whether it may be read.
        async Task<string> PvWaitText(string text, bool gone, int ms)
        {
            if (text.Length == 0 || text.Length > 500)
                return Err("text: 1 to 500 characters");
            long end = Environment.TickCount64 + ms;
            while (true)
            {
                if (pcore == null)
                    return Err("no preview is open", "not_open");
                string src = pcore.Source;
                long nav = pvNavSeq;
                string page = pvLoadWatch.IsRunning ? null : await PvText(new List<int>());
                if (!PvAgentAllowed || !PvAgentMayRead() || PvAgentLeaving)
                    return Err("the page changed to one that Claude may not read", "refused");
                if (
                    page != null
                    && pcore?.Source == src
                    && pvNavSeq == nav
                    && page.Contains(text, StringComparison.OrdinalIgnoreCase) != gone
                )
                    return JsonSerializer.Serialize(new { ok = true, url = src });
                if (Environment.TickCount64 >= end)
                    return Err((gone ? "still there" : "not there") + " after " + ms / 1000 + " s", "timeout");
                await Task.Delay(WaitAgainMs);
            }
        }

        async Task<string> PvAgentCall(string t, JsonElement r, int caller)
        {
            int sign0 = pvSignGen,
                hold0 = f.pvHoldGen;
            // where an address may be opened is judged with the address itself
            if (t != "preview.open" && !PvAgentAllowed)
            {
                PvAudit(t, "refused (switch off)");
                return Err(AgentOff, "disabled");
            }
            bool lab = Array.IndexOf(LabCalls, t) >= 0,
                acts = lab || Array.IndexOf(ActCalls, t) >= 0;
            if (acts && !PvAgentMayAct)
            {
                PvAudit(t, "refused (may only look)");
                return Err(ActOff + f.PvAskOwner(caller, "act"), "disabled");
            }
            long L(string k, long def)
            {
                return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long x) ? x : def;
            }
            bool B(string k)
            {
                return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
            }
            string S(string k)
            {
                return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
            }
            // A preview that sleeps opens again for the agent.
            bool? woke = null;
            if (pcore == null && pvSleepUrl != null && t != "preview.state" && t != "preview.open")
            {
                PvWakeUp();
                woke = await PvWaitNav(PvNavigateMs); // asked after it, because waking ends every wait before it
            }
            string res;
            // an allowed page can move the preview elsewhere, so every read asks again
            bool mayRead = PvAgentMayRead() && !PvAgentLeaving;
            const string NotReadable =
                "refused: the preview shows a page Claude may not read (Claude may read localhost pages, files from folders you opened yourself, and websites when you allowed the whole browser)";
            if (
                !mayRead
                && Array.IndexOf(
                    new[]
                    {
                        "preview.state",
                        "preview.open",
                        "preview.reload",
                        "preview.back",
                        "preview.forward",
                        "preview.full",
                        "preview.close",
                    },
                    t
                ) < 0
            )
                t = "refused";
            // the page waits for an answer, so everything else would wait with it
            else if (
                pvDialog != null
                && (acts || t == "preview.text" || t == "preview.verify" || t == "preview.locate" || t == "preview.pdf")
                && t != "preview.dialog"
            )
                t = "asks";
            if (t != "refused" && t != "asks")
                PvStepStarts(t, r);
            switch (lab && t != "refused" && t != "asks" ? "lab" : t)
            {
                case "asks":
                    res = JsonSerializer.Serialize(
                        new
                        {
                            ok = false,
                            code = "dialog",
                            error = "The page asks something first. Answer it: chilli-cli preview dialog accept [TEXT] | dismiss",
                            dialog = pvDialog,
                        }
                    );
                    break;
                case "lab":
                    res = await PvLabCall(t, r);
                    PvOnThisSystem(t, r, ref res);
                    break;
                case "preview.fill":
                case "preview.check":
                case "preview.upload":
                case "preview.drop":
                case "preview.mouse":
                case "preview.hold":
                case "preview.highlight":
                case "preview.emulate":
                    res = await PvAct(t, r);
                    break;
                case "preview.dialog":
                    res = await PvAnswerDialog(r);
                    break;
                case "preview.verify":
                    res = await PvVerify(r);
                    break;
                case "preview.locate":
                    res = await PvLocate(r);
                    break;
                case "preview.pdf":
                    res = await PvWithoutCursor(() => PvPdf(B("landscape")));
                    break;
                case "preview.video":
                    res = await PvVideoCall(r);
                    break;
                case "preview.trace":
                    res = PvTraceCall(S("do"));
                    break;
                case "preview.say":
                    res = S("text").Trim().Length > 0 ? Ok() : Err("text is missing");
                    break;
                case "preview.handover":
                    if (!B("wait"))
                        PvAudit(t, "ok");
                    return await f.PvHandover(r, Session, pvLab);
                case "preview.steps":
                    res = PvStepsCall(S("do"));
                    break;
                case "preview.audit":
                    res = await PvInspect();
                    break;
                case "preview.downloads":
                    res = Ok(
                        new
                        {
                            ok = true,
                            downloads = pvDowns,
                            deleteAfterMinutes = ShotMinutes,
                        }
                    );
                    break;
                case "preview.full":
                    res = await PvAskWindow("max", !B("off"));
                    break;
                case "preview.pick":
                    res = await PvAskWindow("ask");
                    break;
                case "preview.close":
                    res = await PvCloseAll();
                    PvAudit(t, res.StartsWith("{\"ok\":true") ? "ok" : "refused");
                    return res; // this tab is gone

                case "preview.click":
                case "preview.type":
                case "preview.key":
                case "preview.scroll":
                case "preview.hover":
                case "preview.select":
                case "preview.drag":
                    res = await PvAct(t, r);
                    break;
                case "preview.size":
                    res = await PvAgentSize(S("size"), (int)L("w", 0), (int)L("h", 0));
                    break;
                case "preview.wait":
                {
                    int ms = (int)Math.Clamp(L("ms", 10000), 100, 30000);
                    res =
                        S("url").Length > 0 || S("request").Length > 0 || B("idle") || B("just")
                            ? await PvWaitFor(r, ms)
                            : await PvWaitText(S("text"), B("gone"), ms);
                    break;
                }
                case "preview.back":
                case "preview.forward":
                {
                    bool back = t == "preview.back";
                    if (pcore == null || !(back ? pcore.CanGoBack : pcore.CanGoForward))
                    {
                        res = Err(back ? "there is no page before this one" : "there is no page after this one");
                        break;
                    }
                    var wait = PvWaitNav(PvNavigateMs);
                    long nav = pvNavSeq,
                        began = Environment.TickCount64;
                    bool ok = false;
                    pvActing = true; // it leads only where an agent may go
                    try
                    {
                        if (back)
                            pcore.GoBack();
                        else
                            pcore.GoForward();
                        // many sites only change what they show, and then nothing is loaded
                        while (!wait.IsCompleted && pvNavSeq == nav && Environment.TickCount64 - began < InPageMs)
                            await Task.Delay(50);
                        ok = !wait.IsCompleted && pvNavSeq == nav || await wait;
                    }
                    finally
                    {
                        pvActing = false;
                    }
                    res = JsonSerializer.Serialize(
                        new
                        {
                            ok,
                            url = PvAgentMayRead() ? pcore?.Source ?? "" : "(hidden: not readable by Claude)",
                            error = ok ? PvHttpError() : PvAgentError("not loaded within 20 s"),
                        }
                    );
                    break;
                }
                case "refused":
                    res = Err(NotReadable, "refused");
                    break;
                case "preview.state":
                    res = JsonSerializer.Serialize(
                        new
                        {
                            ok = true,
                            session = Session,
                            open = pcore != null,
                            asleep = pcore == null && pvSleepUrl != null,
                            url = mayRead ? pcore?.Source ?? "" : "(hidden: not readable by Claude)",
                            title = pcore != null && mayRead ? TextClean.Clean(pcore.DocumentTitle, 300) : "",
                            readable = mayRead,
                            loading = pvLoadWatch.IsRunning,
                            loadMs = pvLoadMs,
                            shown = pvShown,
                            suspended = pcore != null && SafeSuspended(),
                            viewport = new
                            {
                                width = pvCssW,
                                height = pvCssH,
                                zoom = pvZoom,
                            },
                            engine = pvEngine,
                            blocked = pvBlocked,
                            consoleLast = pvCons.LastSeq,
                            networkLast = pvNet.LastSeq,
                            http = pvHttp,
                            incognito = pvSecret,
                            yours = pvLab,
                            dialog = mayRead ? pvDialog : null,
                            video = pvVideo != null,
                            trace = pvTrace != null,
                            error = PvAgentError(),
                        }
                    );
                    break;
                case "preview.open":
                {
                    bool web = PreviewUrl.IsWebsite(S("url"), f.PvAllowHosts());
                    var chk = web
                        ? PreviewUrl.Check(S("url"), null, true)
                        : PreviewUrl.AgentCheck(S("url"), f.PvAllowHosts(), f.PvOwnerDirs(Session));
                    if (!chk.Ok)
                    {
                        res = Err("refused: " + chk.Why, "refused");
                        break;
                    }
                    if (!PvAgentMayOpen(web))
                    {
                        PvAudit(t, "refused (turned off meanwhile)");
                        return Err(web ? WebOff : AgentOff, "disabled");
                    }
                    // It does not count as opened by the user. The page shows the preview in the viewer of its session.
                    if (pcore == null || web != pvWeb)
                    {
                        PvOpen(chk.Url, PvBy.Agent, web);
                        sign0 = pvSignGen; // the page before it ended here
                        PvPost(new { ev = "agentOpen", url = chk.Url });
                    }
                    else
                        PvNavigate(chk);
                    bool ok = await PvWaitNav(PvNavigateMs); // asked after the page before it ended, which ends every wait
                    if (!PvAgentMayRead())
                    {
                        res = Err(NotReadable);
                        break;
                    }
                    res = JsonSerializer.Serialize(
                        new
                        {
                            ok,
                            url = pcore?.Source ?? "",
                            title = pcore != null ? TextClean.Clean(pcore.DocumentTitle, 300) : "",
                            error = ok ? PvHttpError() : PvAgentError("not loaded within 20 s"),
                        }
                    );
                    break;
                }
                case "preview.reload":
                {
                    if (pcore == null)
                    {
                        res = Err("no preview is open", "not_open");
                        break;
                    }
                    bool ok = woke == true; // it was loaded a moment ago
                    if (!ok)
                    {
                        var wait = PvWaitNav(PvNavigateMs);
                        try
                        {
                            if (pcore.IsSuspended)
                                pcore.Resume();
                        }
                        catch { }
                        pcore.Reload();
                        ok = await wait;
                    }
                    res = JsonSerializer.Serialize(
                        new
                        {
                            ok,
                            url = PvAgentMayRead() ? pcore?.Source ?? "" : "(hidden: not readable by Claude)",
                            error = ok ? PvHttpError() : PvAgentError("not loaded within 20 s"),
                        }
                    );
                    break;
                }
                case "preview.screenshot":
                {
                    string src0 = pcore?.Source;
                    long nav0 = pvNavSeq;
                    string file;
                    pvShotScale = 0;
                    try
                    {
                        var how = new ShotHow
                        {
                            Type =
                                S("type") == "jpeg" ? "jpeg"
                                : S("type") == "webp" ? "webp"
                                : "png",
                            Scale = Math.Clamp(Tn(r, "scale", 1), 0.1, 4),
                            Clear = B("clear"),
                            Area = PvAreaOf(r),
                        };
                        if (S("ref").Length > 0)
                            how.Element = await PvTargetOf(pcore ?? throw new ActFailed("no preview is open"), S("ref"));
                        int width = (int)Math.Max(0, Math.Min(3840, L("width", 0)));
                        file = PvSaveShot(await PvUnheld(hold0, PvWithoutCursor(() => PvShotPng(width, B("fullPage"), how))), width, B("fullPage"), how.Type);
                    }
                    catch (ActFailed e)
                    {
                        res = Err(e.Message);
                        break;
                    }
                    if (!PvAgentAllowed || !PvAgentMayRead() || PvAgentLeaving || pcore?.Source != src0 || pvNavSeq != nav0)
                    {
                        try
                        {
                            File.Delete(file);
                        }
                        catch { }
                        res = Err(NotReadable);
                        break;
                    }
                    res = JsonSerializer.Serialize(
                        new
                        {
                            ok = true,
                            path = file,
                            bytes = new FileInfo(file).Length,
                            deleteAfterMinutes = 10,
                            note = PreviewInput.ScaleNote(pvShotScale),
                        }
                    );
                    break;
                }
                case "preview.console":
                {
                    int lim = (int)Math.Max(1, Math.Min(1000, L("limit", 200)));
                    string level = S("level");
                    int least = Array.IndexOf(ConsoleLevels, level);
                    if (level.Length > 0 && least < 0)
                    {
                        res = Err("level: " + string.Join(", ", ConsoleLevels));
                        break;
                    }
                    if (B("clear"))
                        pvConsFrom = pvCons.LastSeq;
                    var list = pvCons.Since(
                        Math.Max(L("since", 0), pvConsFrom),
                        lim,
                        x => x.seq,
                        x => x.agentOk && Array.IndexOf(ConsoleLevels, x.level) >= least
                    );
                    res = JsonSerializer.Serialize(
                        new
                        {
                            ok = true,
                            capturing = pvCdpOn,
                            last = pvCons.LastSeq,
                            entries = list,
                        },
                        PvJson
                    );
                    break;
                }
                case "preview.network":
                {
                    int lim = (int)Math.Max(1, Math.Min(500, L("limit", 200)));
                    bool every = B("all"),
                        parts = B("parts");
                    string find = S("filter");
                    var match = find.Length > 0 ? PreviewWords.Matcher(find) : _ => true;
                    if (match == null)
                    {
                        res = Err("filter: words, or a pattern like /api/i");
                        break;
                    }
                    var from = every ? pvAll : pvNet;
                    var list = from.Since(
                        L("since", 0),
                        lim,
                        x => x.seq,
                        x => x.agentOk && match(x.url) && (!every || parts || !PreviewWords.Plain(x))
                    );
                    res = JsonSerializer.Serialize(
                        new
                        {
                            ok = true,
                            capturing = pvCdpOn,
                            last = from.LastSeq,
                            entries = list,
                        },
                        PvJson
                    );
                    break;
                }
                case "preview.text":
                    res = await PvReadText(r);
                    break;
                default:
                    res = Err("unknown call");
                    break;
            }
            // the user took the page while this call ran: they may be typing a password already
            if (f.PvHeld(Session) || f.pvHoldGen != hold0)
            {
                PvAudit(t, "refused (the user took the page meanwhile)");
                return Err(HeldText, "paused");
            }
            // a sign-in or the switch changed while this call ran
            if (!PvAgentAllowed || pvSignGen != sign0)
            {
                PvAudit(t, "refused (turned off meanwhile)");
                return Err(PvSignedIn ? SignedInOff : "Access to the preview was turned off.", "disabled");
            }
            PvAudit(t, res.StartsWith("{\"ok\":true") ? "ok" : "failed");
            // the pane flashes its "Agents can see this preview" sign
            PvPost(new { ev = "agentCall", call = t });
            return res;
        }
    }
}
