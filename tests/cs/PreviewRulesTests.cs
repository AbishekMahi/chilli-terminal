using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;

// app/PreviewRules.cs: the words for a page that did not open, when it is tried again, which hidden previews sleep, and
// which session's preview a program gets.
static class PreviewRulesTests
{
    static PreviewSleep.Item It(int id, long at, bool hidden = true, bool busy = false, bool signin = false)
    {
        return new PreviewSleep.Item
        {
            Id = id,
            HiddenAt = at,
            Hidden = hidden,
            Busy = busy,
            LosesSignin = signin,
        };
    }

    public static void Run(string dir, Action<string, Func<bool>> T)
    {
        T(
            "fail words: Windows",
            () =>
                PreviewFail.FromWindows("CannotConnect", false) == "down"
                && PreviewFail.FromWindows("Unknown", false) == "down"
                && PreviewFail.FromWindows("Timeout", false) == "slow"
                && PreviewFail.FromWindows("ConnectionReset", false) == "broken"
                && PreviewFail.FromWindows("CertificateIsInvalid", false) == "cert"
                && PreviewFail.FromWindows("HostNameNotResolved", false) == "name"
                && PreviewFail.FromWindows("OperationCanceled", false) == "stopped"
                && PreviewFail.FromWindows("CannotConnect", true) == "missing"
                && PreviewFail.FromWindows(null, false) == "other"
        );
        T(
            "fail words: Mac",
            () =>
                PreviewFail.FromMac(-1004, false) == "down"
                && PreviewFail.FromMac(-1001, false) == "slow"
                && PreviewFail.FromMac(-1005, false) == "broken"
                && PreviewFail.FromMac(-1202, false) == "cert"
                && PreviewFail.FromMac(-1003, false) == "name"
                && PreviewFail.FromMac(-999, false) == "stopped"
                && PreviewFail.FromMac(-1100, true) == "missing"
                && PreviewFail.FromMac(1, false) == "other"
        );
        T(
            "retry: only what a server can mend by itself",
            () =>
                new[] { "down", "slow", "broken" }.All(PreviewFail.Retries)
                && !new[] { "cert", "name", "missing", "stopped", "crashed", "other", "" }.Any(PreviewFail.Retries)
        );
        var lan = new List<string> { "192.168.1.9" };
        T(
            "retry: asks this computer only",
            () =>
                PreviewProbe.May(PreviewUrl.Check("http://localhost:5173/", lan))
                && !PreviewProbe.May(PreviewUrl.Check("http://192.168.1.9:80/", lan))
                && !PreviewProbe.May(PreviewUrl.Check("https://example.com/", lan))
                && !PreviewProbe.May(null)
        );
        T("retry: slower after a minute", () => PreviewProbe.Delay(1) == 1000 && PreviewProbe.Delay(60) == 3000);
        T(
            "retry: sees a server come up",
            () =>
            {
                var l = new TcpListener(IPAddress.Loopback, 0);
                l.Start();
                int port = ((IPEndPoint)l.LocalEndpoint).Port;
                bool up = PreviewProbe.Answers("127.0.0.1", port).Result;
                l.Stop();
                return up && !PreviewProbe.Answers("127.0.0.1", port).Result;
            }
        );
        T(
            "sleep: the longest hidden go first, three stay awake",
            () =>
                PreviewSleep
                    .TooMany(new List<PreviewSleep.Item> { It(1, 50), It(2, 10), It(3, 30), It(4, 0, hidden: false), It(5, 20) })
                    .SequenceEqual(new[] { 2, 5 })
        );
        T(
            "sleep: never one that is seen, busy or would lose a sign-in",
            () =>
                PreviewSleep
                    .TooMany(
                        new List<PreviewSleep.Item>
                        {
                            It(1, 1, busy: true),
                            It(2, 2, signin: true),
                            It(3, 3, hidden: false),
                            It(4, 4),
                            It(5, 5, busy: true),
                        }
                    )
                    .SequenceEqual(new[] { 4 })
        );
        T(
            "sleep: three or fewer stay",
            () => PreviewSleep.TooMany(new List<PreviewSleep.Item> { It(1, 1), It(2, 2), It(3, 3) }).Count == 0
        );
        T(
            "sleep: after a long time hidden",
            () =>
                PreviewSleep.LongHidden(It(1, 0), PreviewSleep.HiddenMs)
                && !PreviewSleep.LongHidden(It(1, 0), PreviewSleep.HiddenMs - 1)
                && !PreviewSleep.LongHidden(It(1, 0, hidden: false), PreviewSleep.HiddenMs * 2)
                && !PreviewSleep.LongHidden(It(1, 0, signin: true), PreviewSleep.HiddenMs * 2)
        );
        int Pick(int caller, int asked, int shown, bool acts = false)
        {
            return PreviewTarget.Pick(caller, asked, shown, acts, id => id < 10, id => id == 7, out _);
        }
        T("agent: a program in a session gets its own preview", () => Pick(3, 0, 5) == 3 && Pick(3, 3, 5) == 3);
        T(
            "agent: never the one of another session",
            () =>
                Pick(3, 5, 5) == 0
                && PreviewTarget.Pick(3, 5, 5, false, _ => true, _ => false, out string why) == 0
                && why.StartsWith("refused")
        );
        T(
            "agent: from outside, the one named or the one on the screen",
            () =>
                Pick(0, 4, 5) == 4
                && Pick(0, 0, 5) == 5
                && Pick(0, 44, 5) == 0
                && Pick(0, 0, 0) == 0
                && Pick(0, 0, 5, true) == 0
                && Pick(0, 5, 5, true) == 5
        );
        T(
            "agent: from outside, never a session that has a key",
            () => Pick(0, 7, 5) == 0 && Pick(0, 0, 7) == 0 && Pick(0, 7, 7, true) == 0 && Pick(7, 0, 5) == 7 && Pick(5, 7, 7) == 0
        );
    }
}
