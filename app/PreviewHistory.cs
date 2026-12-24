using System;
using System.Collections.Generic;
using System.Text.Json;

// Which console and network entries of the preview Claude may read. Every entry is judged when it is created: may
// Claude read the document that made it?
// A request belongs to the document of its loader, a console message to the frame of its execution context, a browser
// log line to its request. A frame is readable only if its document and all its parents are, up to the main frame.
// What cannot be tied to a document is hidden, a hidden entry never becomes visible again, and a full table takes no
// new readable entry. The user's own panel shows everything.
sealed class PreviewHistory
{
    sealed class FrameInfo
    {
        public bool ok;
        public string loader = "",
            url = "",
            parent = "";
    }

    sealed class Pending
    {
        public bool ok;
        public string frame = "";
    }

    readonly Func<string, bool> readable;
    readonly Func<long> clock;
    readonly Dictionary<string, FrameInfo> frames = new Dictionary<string, FrameInfo>();

    // document requests by loader, not shown yet; the oldest goes first when full
    readonly Dictionary<string, Pending> navs = new Dictionary<string, Pending>();
    readonly Queue<string> navOrder = new Queue<string>();
    readonly Dictionary<long, bool> contexts = new Dictionary<long, bool>();
    readonly Dictionary<string, bool> reqs = new Dictionary<string, bool>();
    readonly Queue<string> reqOrder = new Queue<string>();
    string mainFrame;
    long graceUntil = long.MinValue;
    bool leaving;
    const int MaxDepth = 32;
    public const int MaxFrames = 100,
        MaxPendingNavs = 50,
        MaxContexts = 500,
        MaxRequests = 2000,
        GraceMs = 2000;

    public PreviewHistory(Func<string, bool> readable, Func<long> clock = null)
    {
        this.readable = readable ?? (_ => false);
        this.clock = clock ?? (() => Environment.TickCount64);
    }

    public int Contexts => contexts.Count;
    public int Requests => reqs.Count;
    public int Loaders
    {
        get
        {
            int n = 0;
            foreach (var f in frames.Values)
                if (f.loader.Length > 0)
                    n++;
            return n + navs.Count;
        }
    }

    // A page Claude may not read is being left: reads are refused until EndLeaving, and log lines without a request
    // stay hidden for GraceMs more.
    public bool Leaving => leaving;

    public void StartLeaving()
    {
        leaving = true;
    }

    public void EndLeaving()
    {
        if (!leaving)
            return;
        leaving = false;
        graceUntil = clock() + GraceMs;
    }

    public void Clear()
    {
        frames.Clear();
        navs.Clear();
        navOrder.Clear();
        contexts.Clear();
        reqs.Clear();
        reqOrder.Clear();
        mainFrame = null;
        leaving = false;
        graceUntil = long.MinValue;
    }

    bool Ok(string url)
    {
        if (string.IsNullOrEmpty(url) || url.StartsWith("about:", StringComparison.OrdinalIgnoreCase))
            return false;
        try
        {
            return readable(url);
        }
        catch
        {
            return false;
        }
    }

    static string NoHash(string u)
    {
        if (string.IsNullOrEmpty(u))
            return "";
        int h = u.IndexOf('#');
        return h >= 0 ? u.Substring(0, h) : u;
    }

    // ---- Frames (Page domain) ----
    void Frame(JsonElement f)
    {
        string id = S(f, "id");
        if (id.Length == 0)
            return;
        string parent = S(f, "parentId"),
            loader = S(f, "loaderId"),
            url = S(f, "url");
        // An empty subframe has the readability of its parent. Any other document needs the request of its loader,
        // which was judged over every redirect; without one it is hidden.
        bool inherit = parent.Length > 0 && InheritsParent(url);
        bool ok = inherit || (Ok(url) && loader.Length > 0 && navs.TryGetValue(loader, out var p) && p.ok);
        frames.TryGetValue(id, out var known);
        if (!inherit && known != null && known.loader == loader && loader.Length > 0)
            // the same document again: already judged
            ok = known.ok && Ok(url);
        if (!frames.TryGetValue(id, out var fi))
        {
            if (frames.Count >= MaxFrames)
            {
                // full: a new subframe stays unknown, a new main frame starts over
                if (parent.Length > 0)
                {
                    if (loader.Length > 0)
                        navs.Remove(loader);
                    return;
                }
                frames.Clear();
                contexts.Clear();
                navs.Clear();
                navOrder.Clear();
            }
            fi = new FrameInfo();
            frames[id] = fi;
        }
        else if (fi.loader != loader || loader.Length == 0)
            // the frames left from the old document never become readable through the new one
            StaleDescendants(id);
        fi.ok = ok;
        fi.loader = loader;
        fi.url = NoHash(url);
        fi.parent = parent;
        if (parent.Length == 0)
            mainFrame = id;
        if (loader.Length > 0)
            navs.Remove(loader);
    }

    static bool InheritsParent(string url)
    {
        return url != null
            && (
                url.Equals("about:blank", StringComparison.OrdinalIgnoreCase)
                || url.Equals("about:srcdoc", StringComparison.OrdinalIgnoreCase)
            );
    }

    // The document of the frame and of every parent up to the current main frame. An unknown frame, a frame without a
    // parent that is not the main frame, or a very deep chain is unreadable.
    bool Eff(string id)
    {
        for (int depth = 0; depth < MaxDepth && id != null; depth++)
        {
            if (!frames.TryGetValue(id, out var f) || !f.ok)
                return false;
            if (f.parent.Length == 0)
                return id == mainFrame;
            id = f.parent;
        }
        return false;
    }

    bool MainOk => mainFrame != null && Eff(mainFrame);

    bool Under(string id, string ancestor)
    {
        for (int depth = 0; depth < MaxDepth && frames.TryGetValue(id, out var f) && f.parent.Length > 0; depth++)
        {
            if (f.parent == ancestor)
                return true;
            id = f.parent;
        }
        return false;
    }

    void StaleDescendants(string id)
    {
        foreach (var kv in frames)
            if (kv.Key != id && Under(kv.Key, id))
                kv.Value.ok = false;
    }

    // Page.getFrameTree, for a capture that starts in the middle of a page.
    public void FrameTree(string json)
    {
        try
        {
            using (var d = JsonDocument.Parse(json))
            {
                var stack = new Stack<JsonElement>();
                var root = O(d.RootElement, "frameTree");
                if (root.ValueKind == JsonValueKind.Object)
                    stack.Push(root);
                int guard = 0;
                while (stack.Count > 0 && guard++ < MaxFrames)
                {
                    var n = stack.Pop();
                    Frame(O(n, "frame"));
                    var kids = O(n, "childFrames");
                    if (kids.ValueKind == JsonValueKind.Array)
                        foreach (var k in kids.EnumerateArray())
                            stack.Push(k);
                }
            }
        }
        catch { }
    }

    // Page.frameNavigated {frame:{id, parentId?, loaderId, url}}
    public void FrameNavigated(string json)
    {
        try
        {
            using (var d = JsonDocument.Parse(json))
                Frame(O(d.RootElement, "frame"));
        }
        catch { }
    }

    // Page.navigatedWithinDocument: the same document, but the new URL must be readable too.
    public void SameDocument(string json)
    {
        try
        {
            using (var d = JsonDocument.Parse(json))
            {
                string id = S(d.RootElement, "frameId"),
                    url = S(d.RootElement, "url");
                if (frames.TryGetValue(id, out var fi))
                {
                    fi.ok = fi.ok && Ok(url);
                    fi.url = NoHash(url);
                }
            }
        }
        catch { }
    }

    // Page.frameDetached: the frame and its loader are forgotten.
    public void FrameDetached(string json)
    {
        try
        {
            using (var d = JsonDocument.Parse(json))
            {
                string id = S(d.RootElement, "frameId");
                frames.Remove(id);
                if (id == mainFrame)
                    mainFrame = null;
                var gone = new List<string>();
                foreach (var kv in navs)
                    if (kv.Value.frame == id)
                        gone.Add(kv.Key);
                foreach (var k in gone)
                    navs.Remove(k);
            }
        }
        catch { }
    }

    string LoaderUrl(string loader)
    {
        if (string.IsNullOrEmpty(loader))
            return null;
        foreach (var f in frames.Values)
            if (f.loader == loader)
                return f.url;
        return null;
    }

    bool LoaderOk(string loader)
    {
        if (string.IsNullOrEmpty(loader))
            return false;
        foreach (var kv in frames)
            if (kv.Value.loader == loader)
                return Eff(kv.Key);
        return navs.TryGetValue(loader, out var p) && p.ok;
    }

    // ---- Execution contexts (Runtime domain) ----
    // Runtime.executionContextCreated: judged by the document its frame has now.
    public void ContextCreated(string json)
    {
        try
        {
            using (var d = JsonDocument.Parse(json))
            {
                var c = O(d.RootElement, "context");
                long id = L(c, "id");
                if (id == long.MinValue)
                    return;
                string frame = S(O(c, "auxData"), "frameId");
                bool ok = frame.Length > 0 && Eff(frame);
                if (!contexts.ContainsKey(id) && contexts.Count >= MaxContexts)
                    return; // full: unknown
                contexts[id] = ok;
            }
        }
        catch { }
    }

    public void ContextDestroyed(string json)
    {
        try
        {
            using (var d = JsonDocument.Parse(json))
                contexts.Remove(L(d.RootElement, "executionContextId"));
        }
        catch { }
    }

    public void ContextsCleared()
    {
        contexts.Clear();
    }

    // ---- Entries ----
    // Network.requestWillBeSent: remembers and returns whether Claude may read this request; every redirect must be
    // readable.
    public bool Request(string json)
    {
        try
        {
            using (var d = JsonDocument.Parse(json))
            {
                var r = d.RootElement;
                string id = S(r, "requestId");
                if (id.Length == 0)
                    return false;
                string loader = S(r, "loaderId");
                string du = S(r, "documentURL");
                bool doc = S(r, "type") == "Document" || (loader.Length > 0 && id == loader);
                // for an empty frame, its loader decides below
                bool ok = Ok(du) || (!doc && InheritsParent(du) && LoaderUrl(loader) == du);
                if (doc && loader.Length > 0)
                {
                    // the request of a new document: its own URL decides, remembered until the frame shows it
                    if (navs.TryGetValue(loader, out var p))
                    {
                        p.ok = p.ok && ok;
                        ok = p.ok;
                    }
                    else
                    {
                        navs[loader] = new Pending { ok = ok, frame = S(r, "frameId") };
                        navOrder.Enqueue(loader);
                        while (navOrder.Count > 0 && (navs.Count > MaxPendingNavs || navOrder.Count > 4 * MaxPendingNavs))
                            navs.Remove(navOrder.Dequeue());
                    }
                }
                else if (doc)
                    ok = false;
                else
                    ok = ok && LoaderOk(loader); // only from a known readable document
                ok = ok && MainOk && !leaving;
                if (reqs.TryGetValue(id, out bool was))
                {
                    reqs[id] = was && ok;
                    return was && ok;
                }
                reqs[id] = ok;
                reqOrder.Enqueue(id);
                while (reqOrder.Count > MaxRequests)
                    reqs.Remove(reqOrder.Dequeue());
                return ok;
            }
        }
        catch
        {
            return false;
        }
    }

    public bool RequestOk(string id)
    {
        return !string.IsNullOrEmpty(id) && reqs.TryGetValue(id, out bool ok) && ok;
    }

    // Requests still open when an unreadable page is left end under the next page, so they are hidden for good.
    public void HideRequests(IEnumerable<string> ids)
    {
        if (ids == null)
            return;
        foreach (var id in ids)
            if (id != null && reqs.ContainsKey(id))
                reqs[id] = false;
    }

    // Runtime.consoleAPICalled {executionContextId}
    public bool ConsoleOk(string json)
    {
        try
        {
            using (var d = JsonDocument.Parse(json))
                return CtxOk(L(d.RootElement, "executionContextId"));
        }
        catch
        {
            return false;
        }
    }

    // Runtime.exceptionThrown {exceptionDetails:{executionContextId}}
    public bool ExceptionOk(string json)
    {
        try
        {
            using (var d = JsonDocument.Parse(json))
                return CtxOk(L(O(d.RootElement, "exceptionDetails"), "executionContextId"));
        }
        catch
        {
            return false;
        }
    }

    bool CtxOk(long id)
    {
        return id != long.MinValue && contexts.TryGetValue(id, out bool ok) && ok && MainOk && !leaving;
    }

    // Log.entryAdded {entry:{networkRequestId?, url?}}
    public bool LogOk(string json)
    {
        try
        {
            using (var d = JsonDocument.Parse(json))
            {
                var e = O(d.RootElement, "entry");
                string rid = S(e, "networkRequestId");
                if (leaving || !MainOk)
                    return false;
                if (rid.Length > 0)
                    return RequestOk(rid);
                if (clock() < graceUntil)
                    return false;
                string url = NoHash(S(e, "url"));
                if (url.Length == 0)
                    return false;
                // the line names no request: it needs the URL of a frame, and no unreadable frame anywhere
                bool tied = false;
                foreach (var kv in frames)
                {
                    if (!Eff(kv.Key))
                        return false;
                    if (kv.Value.url == url)
                        tied = true;
                }
                return tied;
            }
        }
        catch
        {
            return false;
        }
    }

    static JsonElement O(JsonElement e, string k)
    {
        return e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) ? v : default;
    }

    static string S(JsonElement e, string k)
    {
        return e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : "";
    }

    static long L(JsonElement e, string k)
    {
        return
            e.ValueKind == JsonValueKind.Object
            && e.TryGetProperty(k, out var v)
            && v.ValueKind == JsonValueKind.Number
            && v.TryGetInt64(out long x)
            ? x
            : long.MinValue;
    }
}
