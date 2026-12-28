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

    long errorShown = -ErrorEveryMs;
    const int ErrorEveryMs = 60000;

    // An error of the window that nothing caught: it is logged and the window goes on. Until the page is there to say so,
    // Windows shows the error itself.
    void WatchErrors()
    {
#if MAC
        MacLog.Failed = () => OnUi(SayError);
#else
        System.Windows.Forms.Application.ThreadException += (s, e) =>
        {
            CrashLog.Write("window", e.Exception);
            SayError();
        };
#endif
    }

    // at most once a minute: a timer that fails every second must not fill the screen
    void SayError()
    {
        if (Environment.TickCount64 - errorShown < ErrorEveryMs)
            return;
        errorShown = Environment.TickCount64;
        PostToast("Something in Chilli went wrong. Your sessions keep running. Settings > About has a problem report.");
    }

    string PageEngine()
    {
#if MAC
        using (var key = new Foundation.NSString("CFBundleShortVersionString"))
        {
            var web = Foundation.NSBundle.FromClass(new ObjCRuntime.Class(typeof(WebKit.WKWebView)));
            return ("WebKit " + web?.ObjectForInfoDictionary(key)).TrimEnd();
        }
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
        if (!Os.Mac) // a Mac always draws with it
            yield return "Graphics card for pages: " + (CfgBool("engine.gpu", false) ? "on" : "off");
    }
}
