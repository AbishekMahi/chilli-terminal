using System;
using System.Threading.Tasks;

// Looks whether the server of a failed page is up, and loads the page again when it is. Runs only while the page can be seen.
// Used on both systems.
sealed class PreviewRetry : IDisposable
{
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = PreviewProbe.FirstMs };
    readonly Func<PreviewUrlResult> target; // null = there is nothing to wait for now
    readonly Action reload;
    int tries,
        reloads;
    bool looking,
        disposed;

    public PreviewRetry(Func<PreviewUrlResult> target, Action reload)
    {
        this.target = target;
        this.reload = reload;
        timer.Tick += async (s, e) => await Look();
    }

    public void Start()
    {
        if (disposed || looking || reloads >= PreviewProbe.MaxReloads)
            return;
        tries = 0;
        timer.Interval = PreviewProbe.FirstMs;
        timer.Start();
    }

    public void Stop()
    {
        timer.Stop();
    }

    // A page came.
    public void Worked()
    {
        reloads = 0;
    }

    async Task Look()
    {
        timer.Stop();
        var asked = target();
        if (looking || !PreviewProbe.May(asked))
            return;
        looking = true;
        bool up = await PreviewProbe.Answers(asked.Host, asked.Port);
        looking = false;
        var now = disposed ? null : target();
        if (!PreviewProbe.May(now))
            return;
        if (up && now.Url == asked.Url)
        {
            reloads++;
            reload();
            return;
        }
        timer.Interval = PreviewProbe.Delay(++tries);
        timer.Start();
    }

    public void Dispose()
    {
        disposed = true;
        timer.Dispose();
    }
}
