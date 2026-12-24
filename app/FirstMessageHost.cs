using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

// The window side of app\FirstMessage.cs (typing the first message once Claude runs in the session)
partial class MainForm
{
    readonly ConcurrentDictionary<int, long> lastOutTick = new ConcurrentDictionary<int, long>(); // last output per session (first message)

    // wait until Claude runs in session id and the screen is quiet, then type the message; give up after 120 s
    void QueueFirstMessage(int id, string text)
    {
        long start = Environment.TickCount64;
        System.Threading.Tasks.Task.Run(async () =>
        {
            long seen = 0;
            while (Environment.TickCount64 - start < 120000)
            {
                await System.Threading.Tasks.Task.Delay(400);
                if (closing)
                    return;
                if (!sessPid.TryGetValue(id, out int root))
                    continue;
                bool claude = false;
                try
                {
                    var all = MemInfo.Snapshot();
                    var tree = new HashSet<int>(MemInfo.Tree(root, all));
                    foreach (var p in all)
                        if (p.Id != root && tree.Contains(p.Id) && FirstMessage.IsClaudeProcess(p.Name))
                        {
                            claude = true;
                            break;
                        }
                }
                catch { }
                if (!claude)
                {
                    seen = 0;
                    continue;
                }
                long now = Environment.TickCount64;
                if (seen == 0)
                    seen = now;
                lastOutTick.TryGetValue(id, out long lo);
                if (now - seen < 2500 || now - lo < 1200)
                    continue; // Claude is up and has drawn its prompt: quiet for 1.2 s
                var c = client;
                if (c == null)
                    return;
                try
                {
                    c.Send('I', id, FirstMessage.Paste(text));
                    await System.Threading.Tasks.Task.Delay(250);
                    c.Send('I', id, FirstMessage.Submit);
                }
                catch { }
                return;
            }
            try
            {
                BeginInvoke(
                    new Action(
                        () =>
                            Post(
                                "{\"t\":\"toast\",\"text\":\"The first message was not sent: Claude did not start in this session within 2 minutes\"}"
                            )
                    )
                );
            }
            catch { }
        });
    }
}
