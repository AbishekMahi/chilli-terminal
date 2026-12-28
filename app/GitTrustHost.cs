using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;

// The click that lets git run in one repository (rules and file: GitTrust.cs, page: web/git-trust.js).
//   gitTrust {nonce} or {nonces}     The button in the Changes panel. The ticket was given out with the question, names the
// repository and works once. The click counts only from Chilli's own page, with this window in front and the mouse or
// keyboard just used, and never during remote debugging, when a program could press the button. Nothing else calls
// GitTrust.Add.
//   gitAskFor {cwds}     Which of these folders are repositories that are not allowed yet. Starts nothing.
//   gitTrustList and gitTrustRemove {top}     Settings > Git folders.
partial class MainForm
{
    readonly Dictionary<string, (GitTrust.Repo r, DateTime at)> gitAsk = new Dictionary<string, (GitTrust.Repo, DateTime)>();
    bool remoteDebug; // set together with the browser flags in UiWebView.cs

    const int MaxGitAsks = 100,
        MaxAskFolders = 10,
        InputMs = 3000;
    static readonly TimeSpan GitAskLife = TimeSpan.FromMinutes(10);

    string GitAskTicket(GitTrust.Repo r)
    {
        string n = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        lock (gitAsk)
        {
            foreach (var k in gitAsk.Where(x => DateTime.UtcNow - x.Value.at > GitAskLife).Select(x => x.Key).ToList())
                gitAsk.Remove(k);
            // the same question again keeps its ticket, or asking often would push out the tickets of other questions
            var same = gitAsk.FirstOrDefault(x => GitTrust.Same(x.Value.r, r)).Key;
            if (same != null)
                return same;
            while (gitAsk.Count >= MaxGitAsks)
                gitAsk.Remove(gitAsk.OrderBy(x => x.Value.at).First().Key);
            gitAsk[n] = (r, DateTime.UtcNow);
        }
        return n;
    }

#if !MAC
    [StructLayout(LayoutKind.Sequential)]
    struct LastInput
    {
        public uint size,
            time;
    }

    [DllImport("user32")]
    static extern bool GetLastInputInfo(ref LastInput p);

    [DllImport("user32")]
    static extern IntPtr GetForegroundWindow();

    // A hidden test window can never be in front; its tests press the button with the debugger.
    bool OwnerIsHere()
    {
        if (TestHidden)
            return true;
        var l = new LastInput { size = 8 };
        return !remoteDebug
            && GetForegroundWindow() == Handle
            && GetLastInputInfo(ref l)
            && unchecked((uint)Environment.TickCount - l.time) < InputMs;
    }
#endif

    void OnGitTrustMsg(string t, JsonElement r)
    {
        if (!uiMsgFromApp)
        {
            UiAudit("git folder message refused (not the app page)");
            return;
        }
        string S(string k)
        {
            return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
        }
        if (t == "gitAskFor")
        {
            var cwds =
                r.TryGetProperty("cwds", out var cs) && cs.ValueKind == JsonValueKind.Array
                    ? cs.EnumerateArray()
                        .Where(x => x.ValueKind == JsonValueKind.String)
                        .Select(x => x.GetString())
                        .Take(MaxAskFolders)
                        .ToList()
                    : new List<string>();
            Task.Run(() =>
            {
                var asks = new List<object>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var c in cwds)
                    try
                    {
                        if (
                            SafePath.IsLocalDrivePath(c)
                            && GitTrust.Find(c, out var g) == null
                            && g != null
                            && !GitTrust.Has(g)
                            && seen.Add(g.Top)
                        )
                            asks.Add(new { top = g.Top, nonce = GitAskTicket(g) });
                    }
                    catch { }
                PostLater(new { t = "gitAskFor", asks });
            });
            return;
        }
        if (t == "gitTrustRemove")
        {
            bool gone = GitTrust.Remove(S("top"));
            UiAudit("git folder removed" + (gone ? "" : ": not saved"));
        }
        if (t == "gitTrust")
        {
            var nonces =
                r.TryGetProperty("nonces", out var ns) && ns.ValueKind == JsonValueKind.Array
                    ? ns.EnumerateArray()
                        .Where(x => x.ValueKind == JsonValueKind.String)
                        .Select(x => x.GetString())
                        .Take(GitProjects.MaxProjects)
                        .ToList()
                    : new List<string> { S("nonce") };
            string gate =
                remoteDebug && !TestHidden ? "this is not possible while remote debugging is on (engine.extraFlags)"
                : !OwnerIsHere() ? "please click the button yourself, with the Chilli window in front"
                : null;
            string why = nonces.Count == 0 ? "nothing was chosen" : null;
            foreach (string nonce in nonces)
                why = GitAllow(nonce, gate) ?? why;
            PostLater(
                new
                {
                    t = "gitTrusted",
                    ok = why == null,
                    why,
                }
            );
            return;
        }
        PostLater(new { t = "gitTrustList", items = GitTrust.List().Select(x => new { top = x.Top, at = x.At }) });
    }

    // One ticket, used up in every case. gate = why this click does not count.
    string GitAllow(string nonce, string gate)
    {
        (GitTrust.Repo r, DateTime at) a;
        bool had;
        lock (gitAsk)
        {
            had = gitAsk.TryGetValue(nonce, out a);
            gitAsk.Remove(nonce);
        }
        string why = gate ?? (!had || DateTime.UtcNow - a.at > GitAskLife ? "the question is too old, please press again" : null);
        // the folder must still be exactly the one the question was about
        if (
            why == null
            && (
                GitTrust.Find(a.r.Top, out var now) != null
                || now == null
                || now.Top != a.r.Top
                || now.Git != a.r.Git
                || now.Common != a.r.Common
                || now.Id != a.r.Id
            )
        )
            why = "the folder has changed, please press again";
        if (why == null && !GitTrust.Add(a.r))
            why = "it could not be saved";
        UiAudit("git folder " + (why == null ? "allowed (owner)" : "refused: " + why));
        return why;
    }
}
