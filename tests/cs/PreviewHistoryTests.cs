using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

// Console / network entries are tagged with "may Claude read the page that made it"
// when they are created (app\PreviewHistory.cs); Claude's reads filter on that flag (Ring.Since with keep). The event
// sequences below follow the real Chromium order (dumped once: Network.requestWillBeSent (Document) ->
// Runtime.executionContextsCleared -> Page.frameNavigated -> Runtime.executionContextCreated -> console).
static class PreviewHistoryTests
{
    public static void Run(string dir, Action<string, Func<bool>> T)
    {
        var owner = new List<string> { "C:\\featL5\\site" };
        var none = new List<string>();
        Func<string, bool> readable = u => PreviewUrl.AgentCheck(u, none, owner).Ok;
        const string A = "file:///C:/featL5/other/a.html",
            B = "http://127.0.0.1:9412/",
            OWN = "file:///C:/featL5/site/p.html";
        long now = 1000000;
        Func<long> clock = () => now;
        string Q(string s) => JsonSerializer.Serialize(s);
        string Nav(string frame, string loader, string url, string parent = null) =>
            "{\"frame\":{\"id\":"
            + Q(frame)
            + (parent != null ? ",\"parentId\":" + Q(parent) : "")
            + ",\"loaderId\":"
            + Q(loader)
            + ",\"url\":"
            + Q(url)
            + "}}";
        string Ctx(long id, string frame) =>
            "{\"context\":{\"id\":" + id + ",\"origin\":\"x\",\"auxData\":{\"isDefault\":true,\"frameId\":" + Q(frame) + "}}}";
        string Con(long ctx) => "{\"type\":\"log\",\"executionContextId\":" + ctx + ",\"args\":[{\"type\":\"string\",\"value\":\"x\"}]}";
        string Exc(long ctx) => "{\"exceptionDetails\":{\"text\":\"Uncaught\",\"executionContextId\":" + ctx + "}}";
        string Req(
            string id,
            string loader,
            string doc,
            string url = "http://127.0.0.1:9412/slow",
            string type = "Fetch",
            string frame = "M"
        ) =>
            "{\"requestId\":"
            + Q(id)
            + ",\"loaderId\":"
            + Q(loader)
            + ",\"documentURL\":"
            + Q(doc)
            + ",\"frameId\":"
            + Q(frame)
            + ",\"request\":{\"url\":"
            + Q(url)
            + ",\"method\":\"GET\"},\"type\":"
            + Q(type)
            + "}";
        string DocReq(string loader, string url, string frame = "M") => Req(loader, loader, url, url, "Document", frame); // Chromium: a document request's id is its loader id
        string Log(string rid, string url = null) =>
            "{\"entry\":{\"source\":\"network\",\"level\":\"error\",\"text\":\"Failed\""
            + (rid != null ? ",\"networkRequestId\":" + Q(rid) : "")
            + (url != null ? ",\"url\":" + Q(url) : "")
            + "}}";
        PreviewHistory New() => new PreviewHistory(readable, clock);
        void Commit(PreviewHistory x, string frame, string loader, string url, string parent = null)
        {
            x.Request(DocReq(loader, url, frame));
            x.FrameNavigated(Nav(frame, loader, url, parent));
        } // a tracked document request, then its commit
        PreviewHistory OnA()
        {
            var h = New();
            h.Request(DocReq("LA", A));
            Commit(h, "M", "LA", A);
            h.ContextCreated(Ctx(1, "M"));
            return h;
        }
        PreviewHistory OnB()
        {
            var h = New();
            h.Request(DocReq("LB", B));
            Commit(h, "M", "LB", B);
            h.ContextCreated(Ctx(1, "M"));
            return h;
        }
        void ToB(PreviewHistory h)
        {
            h.Request(DocReq("LB", B));
            h.ContextsCleared();
            Commit(h, "M", "LB", B);
            h.ContextCreated(Ctx(1, "M"));
        } // context id 1 reused (new process), as seen live

        T(
            "preview history: readable page: console, exception, requests and its Log entries visible",
            () =>
            {
                var h = OnB();
                return h.ConsoleOk(Con(1))
                    && h.ExceptionOk(Exc(1))
                    && h.Request(Req("r1", "LB", B))
                    && h.RequestOk("r1")
                    && h.LogOk(Log("r1"))
                    && h.LogOk(Log(null, B));
            }
        );
        T(
            "preview history: user-folder file page readable, other folder not",
            () =>
            {
                var h = New();
                Commit(h, "M", "L1", OWN);
                h.ContextCreated(Ctx(1, "M"));
                bool own = h.ConsoleOk(Con(1));
                h.ContextsCleared();
                Commit(h, "M", "L2", A);
                h.ContextCreated(Ctx(2, "M"));
                return own && !h.ConsoleOk(Con(2));
            }
        );
        T(
            "preview history: unreadable page: console, exception, requests, Log hidden",
            () =>
            {
                var h = OnA();
                return !h.ConsoleOk(Con(1))
                    && !h.ExceptionOk(Exc(1))
                    && !h.Request(Req("a1", "LA", A))
                    && !h.RequestOk("a1")
                    && !h.RequestOk("LA")
                    && !h.LogOk(Log("a1"))
                    && !h.LogOk(Log(null, A));
            }
        );
        T(
            "preview history: request started on the unreadable page, completing after a readable page committed: hidden",
            () =>
            {
                var h = OnA();
                h.Request(Req("a1", "LA", A, "http://127.0.0.1:9412/slow?mark=A"));
                ToB(h);
                h.Request(Req("b1", "LB", B));
                return !h.RequestOk("a1") && h.RequestOk("b1") && !h.LogOk(Log("a1"));
            }
        );
        T(
            "preview history: end to end: ring filtered by the creation flag (A's late entries hidden, B's shown, user sees all)",
            () =>
            {
                var h = OnA();
                var ring = new Ring<NetEntry>(500);
                var pending = new Dictionary<string, NetEntry>();
                void Start(string id, string loader, string doc)
                {
                    h.Request(Req(id, loader, doc));
                    pending[id] = new NetEntry { url = id };
                }
                void Finish(string id)
                {
                    var e = pending[id];
                    pending.Remove(id);
                    e.agentOk = h.RequestOk(id);
                    ring.Add(e, (x, s) => x.seq = s);
                }
                Start("a1", "LA", A);
                Start("a2", "LA", A);
                h.StartLeaving();
                h.HideRequests(pending.Keys.ToList()); // NavigationStarting while on A
                ToB(h);
                Start("bx", "LB", B);
                h.EndLeaving();
                Start("b1", "LB", B);
                Finish("a1");
                Finish("bx");
                Finish("b1");
                Finish("a2"); // bx: made while leaving = hidden
                var agent = ring.Since(0, 200, x => x.seq, x => x.agentOk).Select(x => x.url).ToList();
                var all = ring.Since(0, 200, x => x.seq).Select(x => x.url).ToList();
                return agent.SequenceEqual(new[] { "b1" }) && all.Count == 4;
            }
        );
        T(
            "preview history: console message fired late from the unreadable page's context: hidden",
            () =>
            {
                var h = OnA();
                bool before = h.ConsoleOk(Con(1));
                h.ContextsCleared();
                bool between = h.ConsoleOk(Con(1)) || h.ExceptionOk(Exc(1)); // A's context gone, B's not yet created
                Commit(h, "M", "LB", B);
                bool afterNav = h.ConsoleOk(Con(1)); // still no context 1
                h.ContextCreated(Ctx(2, "M"));
                return !before && !between && !afterNav && h.ConsoleOk(Con(2)) && !h.ConsoleOk(Con(1));
            }
        );
        T(
            "preview history: a context destroyed is unknown again (hidden)",
            () =>
            {
                var h = OnB();
                h.ContextCreated(Ctx(5, "M"));
                bool was = h.ConsoleOk(Con(5));
                h.ContextDestroyed("{\"executionContextId\":5}");
                return was && !h.ConsoleOk(Con(5));
            }
        );
        T(
            "preview history: unknown context / frame / loader / request: hidden",
            () =>
            {
                var h = New();
                h.ContextCreated(Ctx(9, "nofr")); // frame never navigated
                return !h.ConsoleOk(Con(9))
                    && !h.ConsoleOk(Con(42))
                    && !h.ExceptionOk("{\"exceptionDetails\":{}}")
                    && !h.ConsoleOk("{}")
                    && !h.RequestOk("never")
                    && !h.RequestOk(null)
                    && !h.LogOk(Log("never"))
                    && !h.LogOk(
                        Log(null, B)
                    ) /* no frame known */
                ;
            }
        );
        T(
            "preview history: unknown loader id: hidden even with a readable document URL",
            () =>
            {
                var h = OnB();
                return !h.Request(Req("u1", "Lunknown", B)) && !h.Request(Req("u2", "", B)) && h.Request(Req("u3", "LB", B));
            }
        );
        T(
            "preview history: no or odd document URL: hidden (empty, about:blank, about:srcdoc, data:)",
            () =>
            {
                var h = OnB();
                return !h.Request(Req("e1", "LB", ""))
                    && !h.Request(Req("e2", "LB", "about:blank"))
                    && !h.Request(Req("e3", "LB", "about:srcdoc"))
                    && !h.Request(Req("e4", "LB", "data:text/html,x"))
                    && !h.Request("{\"requestId\":\"e5\"}")
                    && !h.Request("{}")
                    && !h.Request("not json")
                    && !h.Request(Req("e6", "", B, B, "Document"));
            }
        );
        T(
            "preview history: subresource from an unreadable loader stays hidden even if it claims a readable document",
            () =>
            {
                var h = OnA();
                return !h.Request(Req("s1", "LA", B));
            }
        );
        T(
            "preview history: subresource of a pending (not yet committed) navigation follows that navigation",
            () =>
            {
                var h = OnB();
                h.Request(DocReq("LN", B, "F1"));
                h.Request(DocReq("LX", A, "F2"));
                return h.Request(Req("pn", "LN", B)) && !h.Request(Req("px", "LX", B));
            }
        );
        T(
            "preview history: a committed navigation forgets the frame's old loader (late requests of it hidden)",
            () =>
            {
                var h = OnB();
                ToB2(h);
                return !h.Request(Req("old", "LB", B)) && h.Request(Req("new", "LB2", B));
                void ToB2(PreviewHistory x)
                {
                    x.Request(DocReq("LB2", B + "two"));
                    Commit(x, "M", "LB2", B + "two");
                }
            }
        );
        T(
            "preview history: same-document navigation keeps the loader; to an unreadable URL it turns hidden for good",
            () =>
            {
                var h = OnB();
                h.SameDocument("{\"frameId\":\"M\",\"url\":\"http://127.0.0.1:9412/#/route\"}");
                bool still = h.Request(Req("sd1", "LB", B)) && h.LogOk(Log(null, B));
                h.SameDocument("{\"frameId\":\"M\",\"url\":" + Q(A) + "}");
                bool after = h.Request(Req("sd2", "LB", B));
                h.SameDocument("{\"frameId\":\"M\",\"url\":" + Q(B) + "}");
                return still && !after && !h.Request(Req("sd3", "LB", B));
            }
        );
        T(
            "preview history: redirect chain readable -> unreadable: hidden, and stays hidden if it comes back",
            () =>
            {
                var h = OnB();
                bool hop1 = h.Request(DocReq("L9", B)),
                    hop2 = h.Request(DocReq("L9", A)),
                    hop3 = h.Request(DocReq("L9", B));
                Commit(h, "M", "L9", B); // committed at a readable URL after an unreadable hop: still hidden
                return hop1 && !hop2 && !hop3 && !h.RequestOk("L9") && !h.Request(Req("sub", "L9", B));
            }
        );
        T(
            "preview history: redirect chain unreadable -> readable: hidden",
            () =>
            {
                var h = OnB();
                h.Request(DocReq("L8", A));
                return !h.Request(DocReq("L8", B)) && !h.RequestOk("L8");
            }
        );
        T(
            "preview history: failed requests: the Log message follows the request's flag",
            () =>
            {
                var h = OnA();
                h.Request(Req("fa", "LA", A));
                ToB(h);
                h.Request(Req("fb", "LB", B));
                return !h.LogOk(Log("fa")) && h.LogOk(Log("fb")) && h.LogOk(Log(null, B));
            }
        );
        T(
            "preview history: Log entry without a request: needs a URL of a known readable frame",
            () =>
            {
                var h = OnB();
                return h.LogOk(Log(null, B))
                    && h.LogOk(Log(null, B + "#x"))
                    && !h.LogOk(Log(null))
                    && !h.LogOk(Log(null, "http://127.0.0.1:9412/app.js"))
                    && !h.LogOk(Log(null, A));
            }
        );
        T(
            "preview history: late Log entry without a request after unreadable -> readable: hidden while leaving and for the grace time",
            () =>
            {
                now = 1000000;
                var h = OnA();
                h.StartLeaving();
                ToB(h);
                bool leaving = h.LogOk(Log(null, B)) || h.LogOk(Log(null, A)) || h.LogOk(Log(null));
                h.EndLeaving();
                now += PreviewHistory.GraceMs - 1;
                bool grace = h.LogOk(Log(null, B)) || h.LogOk(Log(null, A));
                now += 2;
                bool afterB = h.LogOk(Log(null, B)),
                    afterA = h.LogOk(Log(null, A));
                return !leaving && !grace && afterB && !afterA && !h.Leaving;
            }
        );
        T(
            "preview history: Log entry without a request hidden while any known frame is unreadable",
            () =>
            {
                var h = OnB();
                Commit(h, "F", "LF", A, "M");
                bool with = h.LogOk(Log(null, B));
                h.FrameDetached("{\"frameId\":\"F\"}");
                return !with && h.LogOk(Log(null, B));
            }
        );
        T(
            "preview history: pending entries of the page that was left are hidden for good",
            () =>
            {
                var h = OnB();
                h.Request(Req("p1", "LB", B));
                h.Request(Req("p2", "LB", B));
                h.HideRequests(new[] { "p1", "unknown", null });
                h.Request(Req("p1", "LB", B)); // a later redirect hop cannot make it visible again
                return !h.RequestOk("p1") && h.RequestOk("p2") && !h.RequestOk("unknown");
            }
        );
        T(
            "preview history: unreadable iframe inside a readable page: its console and requests hidden",
            () =>
            {
                var h = OnB();
                h.Request(DocReq("LF", A, "F"));
                Commit(h, "F", "LF", A, "M");
                h.ContextCreated(Ctx(2, "F"));
                return h.ConsoleOk(Con(1))
                    && !h.ConsoleOk(Con(2))
                    && !h.Request(Req("if", "LF", A, frame: "F"))
                    && !h.Request(Req("if2", "LF", B, frame: "F"))
                    && !h.RequestOk("LF");
            }
        );
        T(
            "preview history: frame detached: its loader and new contexts unknown (hidden)",
            () =>
            {
                var h = OnB();
                Commit(h, "F", "LF", B, "M");
                bool was = h.Request(Req("d1", "LF", B));
                h.FrameDetached("{\"frameId\":\"F\"}");
                h.ContextCreated(Ctx(4, "F"));
                return was && !h.ConsoleOk(Con(4)) && !h.Request(Req("d2", "LF", B));
            }
        );
        T(
            "preview history: capture started mid-page: seeded frames (no tracked document request) stay hidden until the next navigation",
            () =>
            {
                var h = New();
                h.FrameTree(
                    "{\"frameTree\":{\"frame\":{\"id\":\"M\",\"loaderId\":\"LB\",\"url\":"
                        + Q(B)
                        + "},\"childFrames\":[{\"frame\":{\"id\":\"F\",\"parentId\":\"M\",\"loaderId\":\"LF\",\"url\":"
                        + Q(A)
                        + "}}]}}"
                );
                h.ContextCreated(Ctx(1, "M"));
                h.ContextCreated(Ctx(2, "F"));
                bool seeded =
                    h.ConsoleOk(Con(1))
                    || h.ConsoleOk(Con(2))
                    || h.Request(Req("x", "LB", B))
                    || h.Request(Req("y", "LF", B))
                    || h.LogOk(Log(null, B));
                h.ContextsCleared();
                Commit(h, "M", "LB2", B);
                h.ContextCreated(Ctx(3, "M")); // reload: tracked now
                return !seeded && h.ConsoleOk(Con(3)) && h.Request(Req("z", "LB2", B));
            }
        );
        T(
            "preview history: what Runtime/Log.enable replay when the panel opens on a loaded page stays hidden, also after the user allows agents",
            () =>
            {
                var h = New();
                h.FrameTree("{\"frameTree\":{\"frame\":{\"id\":\"M\",\"loaderId\":\"LB\",\"url\":" + Q(B) + "}}}");
                h.ContextCreated(Ctx(1, "M")); // replayed context, then the replayed messages
                bool replay = h.ConsoleOk(Con(1)) || h.LogOk(Log(null, B)) || h.LogOk(Log("r1", B));
                h.FrameNavigated(Nav("M", "LB", B, null));
                h.ContextCreated(Ctx(2, "M")); // same document again: no way back to readable
                return !replay && !h.ConsoleOk(Con(1)) && !h.ConsoleOk(Con(2));
            }
        );
        // Pending navigations (every miss = hidden)
        T(
            "preview history: commit of a loader whose document request overflowed the table: hidden",
            () =>
            {
                var h = OnB();
                h.Request(DocReq("LX", B, "FX"));
                for (int i = 0; i < PreviewHistory.MaxPendingNavs; i++)
                    h.Request(DocReq("P" + i, B, "Fp" + i)); // LX evicted (oldest)
                h.FrameNavigated(Nav("FX", "LX", B, "M"));
                h.ContextCreated(Ctx(2, "FX"));
                return !h.ConsoleOk(Con(2)) && !h.Request(Req("lx", "LX", B)) && h.Request(Req("p0", "P0", B));
            }
        );
        T(
            "preview history: cap boundary: exactly MaxPendingNavs pending loaders all kept, one more evicts only the oldest",
            () =>
            {
                var h = OnB();
                for (int i = 0; i < PreviewHistory.MaxPendingNavs; i++)
                    h.Request(DocReq("P" + i, B, "Fp" + i));
                bool allKept = Enumerable.Range(0, PreviewHistory.MaxPendingNavs).All(i => h.Request(Req("a" + i, "P" + i, B)));
                h.Request(DocReq("Pnew", B, "Fnew"));
                return allKept && !h.Request(Req("b0", "P0", B)) && h.Request(Req("b1", "P1", B)) && h.Request(Req("bn", "Pnew", B));
            }
        );
        T(
            "preview history: commit after the table was cleared (Clear / capture restarted): hidden",
            () =>
            {
                var h = OnB();
                h.Request(DocReq("LN", B));
                h.Clear();
                h.FrameNavigated(Nav("M", "LN", B));
                h.ContextCreated(Ctx(2, "M"));
                return !h.ConsoleOk(Con(2)) && !h.Request(Req("n", "LN", B));
            }
        );
        T(
            "preview history: commit of a loader never seen at all: hidden",
            () =>
            {
                var h = OnB();
                h.ContextsCleared();
                h.FrameNavigated(Nav("M", "Lghost", B));
                h.ContextCreated(Ctx(2, "M"));
                return !h.ConsoleOk(Con(2)) && !h.Request(Req("g", "Lghost", B));
            }
        );
        T(
            "preview history: redirect: an unreadable first hop that ends on a readable URL stays hidden after commit",
            () =>
            {
                var h = OnB();
                h.Request(DocReq("LR", A));
                h.Request(DocReq("LR", B));
                h.ContextsCleared();
                h.FrameNavigated(Nav("M", "LR", B));
                h.ContextCreated(Ctx(2, "M"));
                return !h.RequestOk("LR") && !h.ConsoleOk(Con(2)) && !h.Request(Req("r", "LR", B));
            }
        );
        T(
            "preview history: redirect: readable -> unreadable -> readable hops stay hidden after commit",
            () =>
            {
                var h = OnB();
                h.Request(DocReq("LR", B));
                h.Request(DocReq("LR", A));
                h.Request(DocReq("LR", B + "back"));
                h.ContextsCleared();
                h.FrameNavigated(Nav("M", "LR", B + "back"));
                h.ContextCreated(Ctx(2, "M"));
                return !h.ConsoleOk(Con(2)) && !h.Request(Req("r", "LR", B));
            }
        );
        T(
            "preview history: a commit removes only its own loader: another pending loader of the same frame keeps its unreadable hop",
            () =>
            {
                var h = OnB();
                h.Request(DocReq("L1", A));
                h.Request(DocReq("L2", B)); // two navigations of frame M; L1 went through an unreadable URL
                h.ContextsCleared();
                h.FrameNavigated(Nav("M", "L2", B));
                bool l2 = h.Request(Req("x2", "L2", B));
                h.Request(DocReq("L1", B));
                h.ContextsCleared();
                h.FrameNavigated(Nav("M", "L1", B));
                h.ContextCreated(Ctx(3, "M")); // L1 commits later
                return l2 && !h.ConsoleOk(Con(3)) && !h.Request(Req("x1", "L1", B));
            }
        );
        T(
            "preview history: eviction after many navigations never makes an old loader readable",
            () =>
            {
                var h = OnB();
                h.Request(DocReq("Lbad", A, "Fz"));
                for (int i = 0; i < 1000; i++)
                {
                    Commit(h, "M", "N" + i, B);
                    h.Request(DocReq("Q" + i, B, "Fq" + i));
                }
                h.FrameNavigated(Nav("Fz", "Lbad", B, "M"));
                h.ContextCreated(Ctx(2, "Fz"));
                return !h.ConsoleOk(Con(2))
                    && !h.Request(Req("zb", "Lbad", B))
                    && h.Loaders <= PreviewHistory.MaxFrames + PreviewHistory.MaxPendingNavs
                    && h.Request(Req("ok", "N999", B));
            }
        );
        T(
            "preview history: Clear forgets everything (hidden until tagged again)",
            () =>
            {
                var h = OnB();
                h.Request(Req("c", "LB", B));
                h.StartLeaving();
                h.Clear();
                return !h.ConsoleOk(Con(1)) && !h.RequestOk("c") && !h.LogOk(Log(null, B)) && !h.Leaving && !h.Request(Req("c2", "LB", B));
            }
        );
        T(
            "preview history: a check that throws counts as unreadable",
            () =>
            {
                var h = new PreviewHistory(u => throw new InvalidOperationException());
                Commit(h, "M", "L", B);
                h.ContextCreated(Ctx(1, "M"));
                return !h.ConsoleOk(Con(1)) && !h.Request(Req("t", "L", B)) && !new PreviewHistory(null).Request(DocReq("n", B));
            }
        );
        T(
            "preview history: long session: > 200 navigations, an old unreadable loader is never 'unknown => readable'",
            () =>
            {
                var h = OnA(); // LA unreadable
                for (int i = 0; i < 600; i++)
                {
                    h.Request(DocReq("L" + i, B + i));
                    h.ContextsCleared();
                    Commit(h, "M", "L" + i, B + i);
                    h.Request(Req("q" + i, "L" + i, B + i));
                }
                return !h.Request(Req("lateA", "LA", B))
                    && !h.Request(Req("late0", "L0", B))
                    && h.RequestOk("q599")
                    && h.Request(Req("now", "L599", B + "599"))
                    && h.Loaders <= PreviewHistory.MaxFrames + PreviewHistory.MaxPendingNavs;
            }
        );
        T(
            "preview history: many loaders at once: unreadable ones stay hidden whatever the count",
            () =>
            {
                var h = OnB();
                for (int i = 0; i < 250; i++)
                {
                    string u = i % 2 == 0 ? A : B;
                    h.Request(DocReq("LF" + i, u, "F" + i));
                    Commit(h, "F" + i, "LF" + i, u, "M");
                }
                bool evenHidden = Enumerable.Range(0, 250).Where(i => i % 2 == 0).All(i => !h.Request(Req("x" + i, "LF" + i, B)));
                return evenHidden
                    && h.Request(Req("y1", "LF1", B))
                    && !h.Request(Req("y249", "LF249", B)) /* frame table full: unknown = hidden */
                    && h.Request(Req("m", "LB", B));
            }
        );
        T(
            "preview history: pending navigations that never commit do not pile up (cap, then hidden)",
            () =>
            {
                var h = OnB();
                for (int i = 0; i < 300; i++)
                    h.Request(DocReq("P" + i, B, "Fx" + i));
                bool capped = h.Loaders <= PreviewHistory.MaxFrames + PreviewHistory.MaxPendingNavs;
                bool evicted = !h.Request(Req("pz", "P0", B)); // evicted: unknown loader = hidden
                h.FrameNavigated(Nav("Fx0", "P0", B, "M")); // its late commit: hidden too
                return capped && evicted && !h.Request(Req("pz2", "P0", B)) && h.Request(Req("pk", "P299", B));
            }
        );
        T(
            "preview history: caps: requests <= 2000, contexts <= 500, frames <= 100 (a full table admits nothing as readable)",
            () =>
            {
                var h = OnB();
                for (int i = 0; i < 5000; i++)
                    h.Request(Req("q" + i, "LB", B));
                for (int i = 2; i < 1200; i++)
                    h.ContextCreated(Ctx(i, "M"));
                for (int i = 0; i < 300; i++)
                    Commit(h, "f" + i, "l" + i, B, "M");
                h.ContextCreated(Ctx(5000, "f299"));
                return h.Requests == PreviewHistory.MaxRequests
                    && !h.RequestOk("q0")
                    && h.RequestOk("q4999")
                    && h.Contexts == PreviewHistory.MaxContexts
                    && h.ConsoleOk(Con(1))
                    && !h.ConsoleOk(Con(1100))
                    && !h.ConsoleOk(Con(5000))
                    && h.LogOk(Log(null, B)); // the main frame stays known
            }
        );
        // Frame ancestry
        const string C = "http://localhost:9412/frame";
        T(
            "preview history: ancestry: readable localhost iframe inside an unreadable top page: console, requests, Log all hidden",
            () =>
            {
                var h = OnA();
                h.Request(DocReq("LC", C, "F"));
                Commit(h, "F", "LC", C, "M");
                h.ContextCreated(Ctx(2, "F"));
                return !h.ConsoleOk(Con(2))
                    && !h.ExceptionOk(Exc(2))
                    && !h.Request(Req("cf", "LC", C, frame: "F"))
                    && !h.RequestOk("LC")
                    && !h.LogOk(Log(null, C))
                    && !h.LogOk(Log("cf"));
            }
        );
        T(
            "preview history: ancestry: readable top page with a readable iframe still works",
            () =>
            {
                var h = OnB();
                h.Request(DocReq("LC", C, "F"));
                Commit(h, "F", "LC", C, "M");
                h.ContextCreated(Ctx(2, "F"));
                return h.ConsoleOk(Con(2))
                    && h.Request(Req("cf", "LC", C, frame: "F"))
                    && h.RequestOk("LC")
                    && h.LogOk(Log(null, C))
                    && h.LogOk(Log("cf"));
            }
        );
        T(
            "preview history: ancestry: 3 nesting levels, an unreadable middle frame hides everything below it",
            () =>
            {
                var h = OnB();
                Commit(h, "F1", "L1", C, "M");
                Commit(h, "F2", "L2", A, "F1");
                Commit(h, "F3", "L3", C, "F2");
                h.ContextCreated(Ctx(11, "F1"));
                h.ContextCreated(Ctx(12, "F2"));
                h.ContextCreated(Ctx(13, "F3"));
                return h.ConsoleOk(Con(11))
                    && !h.ConsoleOk(Con(12))
                    && !h.ConsoleOk(Con(13))
                    && h.Request(Req("n1", "L1", C))
                    && !h.Request(Req("n3", "L3", C));
            }
        );
        T(
            "preview history: ancestry: about:blank / about:srcdoc subframes inherit the parent (readable only under a readable parent)",
            () =>
            {
                var h = OnB();
                Commit(h, "S", "LS", "about:srcdoc", "M");
                Commit(h, "K", "LK", "about:blank", "M");
                h.ContextCreated(Ctx(2, "S"));
                h.ContextCreated(Ctx(3, "K"));
                bool under = h.ConsoleOk(Con(2)) && h.ConsoleOk(Con(3)) && h.Request(Req("sr", "LS", "about:srcdoc"));
                var g = OnA();
                Commit(g, "S", "LS", "about:srcdoc", "M");
                g.ContextCreated(Ctx(2, "S"));
                var m = New();
                Commit(m, "M", "LM", "about:blank");
                m.ContextCreated(Ctx(1, "M")); // a top-level about:blank inherits nothing
                return under && !g.ConsoleOk(Con(2)) && !g.Request(Req("sr", "LS", "about:srcdoc")) && !m.ConsoleOk(Con(1));
            }
        );
        T(
            "preview history: ancestry: an about:blank subframe under an unknown parent stays hidden",
            () =>
            {
                var h = OnB();
                Commit(h, "K", "LK", "about:blank", "nobody");
                h.ContextCreated(Ctx(2, "K"));
                return !h.ConsoleOk(Con(2)) && !h.Request(Req("k", "LK", "about:blank"));
            }
        );
        T(
            "preview history: ancestry: OOPIF / frame with an unknown parent or a second parentless frame: hidden",
            () =>
            {
                var h = OnB();
                Commit(h, "O", "LO", C, "ghost");
                h.ContextCreated(Ctx(2, "O"));
                bool oopif = !h.ConsoleOk(Con(2)) && !h.Request(Req("o", "LO", C));
                Commit(h, "P", "LP", C);
                h.ContextCreated(Ctx(8, "M")); // another parentless frame takes the top: the old one is no longer the main frame
                return oopif && !h.ConsoleOk(Con(8)) && !h.Request(Req("om", "LB", B));
            }
        );
        T(
            "preview history: ancestry: the main frame navigating to an unreadable page hides its old children, and they stay hidden after it comes back",
            () =>
            {
                var h = OnB();
                Commit(h, "F", "LC", C, "M");
                bool was = h.Request(Req("c1", "LC", C));
                h.Request(DocReq("LA", A));
                Commit(h, "M", "LA", A);
                h.ContextCreated(Ctx(9, "F"));
                bool underA = h.Request(Req("c2", "LC", C)) || h.ConsoleOk(Con(9));
                h.Request(DocReq("LB2", B));
                Commit(h, "M", "LB2", B); // readable again: the old child is not
                return was && !underA && !h.Request(Req("c3", "LC", C)) && h.RequestOk("c1") && !h.RequestOk("c2"); // old entries keep their creation-time tags
            }
        );
        T(
            "preview history: ancestry: frame detached and re-attached is judged again under its new parent",
            () =>
            {
                var h = OnB();
                Commit(h, "F", "LC", C, "M");
                h.FrameDetached("{\"frameId\":\"F\"}");
                Commit(h, "F", "LC2", C, "M");
                bool back = h.Request(Req("r1", "LC2", C));
                Commit(h, "G", "LG", A, "M");
                h.FrameDetached("{\"frameId\":\"F\"}");
                Commit(h, "F", "LC3", C, "G");
                return back && !h.Request(Req("r2", "LC3", C));
            }
        );
        T(
            "preview history: every tag also needs the top page readable and not being left, at creation time",
            () =>
            {
                var h = OnB();
                Commit(h, "F", "LC", C, "M");
                h.ContextCreated(Ctx(2, "F"));
                h.StartLeaving();
                bool leaving = h.ConsoleOk(Con(1)) || h.ConsoleOk(Con(2)) || h.Request(Req("l1", "LC", C)) || h.LogOk(Log(null, B));
                h.EndLeaving();
                now += PreviewHistory.GraceMs + 1;
                bool backOk = h.ConsoleOk(Con(2)) && h.Request(Req("l2", "LC", C));
                Commit(h, "M", "LA", A); // the top page turns unreadable; context 2 (tagged readable) still alive
                return !leaving && backOk && !h.ConsoleOk(Con(2)) && !h.ConsoleOk(Con(1)) && !h.LogOk(Log("l2")) && h.RequestOk("l2");
            }
        );
        T(
            "preview history: ring caps kept (1000 console / 500 network) and the filter runs before the limit",
            () =>
            {
                var cons = new Ring<ConsoleEntry>(1000);
                var net = new Ring<NetEntry>(500);
                for (int i = 0; i < 3000; i++)
                {
                    cons.Add(new ConsoleEntry { text = "c" + i, agentOk = i % 10 == 0 }, (x, s) => x.seq = s);
                    net.Add(new NetEntry { url = "n" + i, agentOk = i % 10 == 0 }, (x, s) => x.seq = s);
                }
                var a = cons.Since(0, 50, x => x.seq, x => x.agentOk);
                var b = net.Since(0, 1000, x => x.seq, x => x.agentOk);
                return cons.Count == 1000
                    && net.Count == 500
                    && a.Count == 50
                    && a.All(x => x.agentOk)
                    && a.Last().text == "c2990"
                    && b.Count == 50
                    && b.All(x => x.agentOk)
                    && cons.Since(0, 2000, x => x.seq).Count == 1000;
            }
        );
        T(
            "preview history: since is honoured with the filter",
            () =>
            {
                var r = new Ring<ConsoleEntry>(10);
                for (int i = 0; i < 6; i++)
                    r.Add(new ConsoleEntry { agentOk = true }, (x, s) => x.seq = s);
                return r.Since(4, 10, x => x.seq, x => x.agentOk).Select(x => x.seq).SequenceEqual(new long[] { 5, 6 });
            }
        );
        T(
            "preview history: the flag is never serialized (panel and pipe replies keep their shape)",
            () =>
            {
                var o = new JsonSerializerOptions { IncludeFields = true };
                string c = JsonSerializer.Serialize(new ConsoleEntry { agentOk = true }, o),
                    n = JsonSerializer.Serialize(new NetEntry { agentOk = true }, o);
                return !c.Contains("agentOk") && !n.Contains("agentOk") && c.Contains("\"seq\"") && n.Contains("\"status\"");
            }
        );
        T("preview history: a new entry is hidden by default", () => !new ConsoleEntry().agentOk && !new NetEntry().agentOk);
    }
}
