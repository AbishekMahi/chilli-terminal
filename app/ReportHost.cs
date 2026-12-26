using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;

// Settings > About > Problem report: the text is shown first, and only the user's click copies it. Nothing is sent.
partial class MainForm
{
    static readonly DateTime windowStart = DateTime.UtcNow;

    void SendReport()
    {
        PostNow(new { t = "report", text = CrashLog.Report(ReportFacts()) });
    }

#if !MAC
    long errorShown = -ErrorEveryMs;
    const int ErrorEveryMs = 60000;

    // An error of the window that nothing caught: it is logged and the window goes on. Until the page is there to say so,
    // the window of .NET shows the error.
    void WatchErrors()
    {
        System.Windows.Forms.Application.ThreadException += (s, e) =>
        {
            CrashLog.Write("window", e.Exception);
            if (Environment.TickCount64 - errorShown < ErrorEveryMs)
                return;
            errorShown = Environment.TickCount64;
            PostToast("Something in Chilli went wrong. Your sessions keep running. Settings > About has a problem report.");
        };
    }
#endif

    string PageEngine()
    {
#if MAC
        return "WebKit";
#else
        return "WebView2 " + (core?.Environment.BrowserVersionString ?? "not started");
#endif
    }

    IEnumerable<string> ReportFacts()
    {
        var c = CultureInfo.InvariantCulture;
        yield return "Chilli " + AppVersion;
        yield return RuntimeInformation.OSDescription.Trim() + " " + RuntimeInformation.OSArchitecture;
        yield return "Page engine " + PageEngine();
        yield return "Memory of this computer "
            + (GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024.0 * 1024 * 1024)).ToString("0.0", c)
            + " GB, of the window program "
            + (Environment.WorkingSet / (1024 * 1024)).ToString(c)
            + " MB";
        yield return "Open for " + (DateTime.UtcNow - windowStart).TotalHours.ToString("0.0", c) + " hours, " + sessPid.Count + " sessions";
        yield return "Graphics card for pages: " + (CfgBool("engine.gpu", false) ? "on" : "off");
    }
}
