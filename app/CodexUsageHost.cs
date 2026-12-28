using System.Threading;
using System.Threading.Tasks;

// The window part of the Codex meter: the page asks (web/usage.js) while a Codex session is open and the window is visible.
partial class MainForm
{
    int codexBusy;

    void OnCodexUsage()
    {
        if (!uiMsgFromApp || Interlocked.Exchange(ref codexBusy, 1) == 1)
            return;
        Task.Run(() =>
        {
            var reading = CodexUsage.Read(CodexUsage.Home());
            codexBusy = 0;
            PostLater(new { t = "codexUsage", reading });
        });
    }
}
