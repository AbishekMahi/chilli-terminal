using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

// What a tester looks for in a page at its size now (web/preview-audit.js, which only reads), with the errors of the console
// and the requests that failed. An agent that may read the page may ask for it.
partial class MainForm
{
    sealed partial class PreviewPane
    {
        const int AuditMs = 8000,
            MaxAuditJson = 200000,
            MaxAuditEntries = 20;

        async Task<string> PvInspect()
        {
            var c = pcore;
            if (c == null)
                return Err("no preview is open", "not_open");
            long nav = pvNavSeq;
            string json;
            try
            {
                string script = await File.ReadAllTextAsync(Path.Combine(f.webDir, "preview-audit.js"));
                json = await PvRunOwn(c, "chilli-audit", script, "chilliAudit()").WaitAsync(TimeSpan.FromMilliseconds(AuditMs));
            }
            catch (Exception)
            {
                return Err("the page did not answer, try again when it is loaded");
            }
            if (pcore != c || pvNavSeq != nav || !PvAgentMayRead() || PvAgentLeaving)
                return Err("the page changed, try again");
            var found = PreviewSteps.Findings(json, MaxAuditJson, out int w, out int h);
            if (found == null)
                return Err("the page gave no answer that can be read");
            foreach (var x in pvCons.Since(Math.Max(pvConsFrom, pvConsPage), 1000, x => x.seq, x => x.agentOk && x.level == "error").Take(MaxAuditEntries))
                found.Add(new PreviewSteps.Finding { what = "error in the console", where = PreviewRedact.Cap(x.text, 300) });
            foreach (var x in pvNet.Since(pvNetPage, 500, x => x.seq, x => x.agentOk && !x.blocked).Take(MaxAuditEntries))
                found.Add(
                    new PreviewSteps.Finding
                    {
                        what = x.status >= 400 ? "request answered " + x.status : "request failed or was slow",
                        where = PreviewRedact.Cap(x.url, 300),
                    }
                );
            return JsonSerializer.Serialize(
                new
                {
                    ok = true,
                    url = c.Source,
                    width = w,
                    height = h,
                    found,
                },
                PvJson
            );
        }
    }
}
