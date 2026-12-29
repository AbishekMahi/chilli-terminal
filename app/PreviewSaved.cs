using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

// "chilli-cli preview steps": what the agent did is kept as commands for "chilli-cli preview run", so that a test which was
// done once can be done again. Elements get names that stay right after a reload. A password is never kept: there the user is
// asked to type it.
partial class MainForm
{
    sealed partial class PreviewPane
    {
        const int MaxSavedSteps = 500;

        static List<string> PvStepsOf(MainForm f, int session)
        {
            return f.pvSteps.TryGetValue(session, out var x) ? x : null;
        }

        string PvStepsCall(string what)
        {
            var list = PvStepsOf(f, Session);
            switch (what)
            {
                case "start":
                    f.pvSteps[Session] = list = new List<string>();
                    if (pcore != null && PvAgentMayRead())
                        list.Add("open " + PreviewSteps.Quote(PreviewRedact.Url(pcore.Source)));
                    return Ok();
                case "stop":
                    if (list == null)
                        return Err("nothing is being kept, begin with: preview steps start");
                    f.pvSteps.Remove(Session);
                    return Ok(new { ok = true, steps = list });
                default:
                    return Err("do: start or stop");
            }
        }

        // Before the call, because the element can be gone after it.
        async Task<Dictionary<string, string>> PvStepNames(string t, JsonElement r)
        {
            var names = new Dictionary<string, string>();
            if (PvStepsOf(f, Session) == null || Array.IndexOf(ActCalls, t) < 0 || pvDialog != null)
                return names;
            var refs = new List<string> { Ts(r, "ref"), Ts(r, "to") };
            if (r.TryGetProperty("fields", out var fields) && fields.ValueKind == JsonValueKind.Array)
                foreach (var x in fields.EnumerateArray().Take(MaxFields))
                    if (x.ValueKind == JsonValueKind.Object)
                        refs.Add(Ts(x, "ref"));
            foreach (string by in refs)
                if (by != null && !names.ContainsKey(by))
                    try
                    {
                        names[by] = await PvLastingName(by);
                    }
                    catch (Exception) { } // without a name the step is not kept, because it could be a password
            return names;
        }

        async Task<string> PvLastingName(string by)
        {
            var c = pcore;
            int id = await PvTargetOf(c, by);
            var (_, attributes) = await PvElement(c, id);
            string secret =
                PvAttribute(attributes, "type").Equals("password", StringComparison.OrdinalIgnoreCase)
                || PvAttribute(attributes, "autocomplete").Contains("password", StringComparison.OrdinalIgnoreCase)
                    ? PreviewSteps.Secret
                    : "";
            if (PreviewInput.Ref(by) == 0)
                return secret + by;
            var x = await PvAxOf(c, id);
            foreach (string name in PreviewSteps.Names(x.Role, x.Name, attributes))
                try
                {
                    if (await PvTargetOf(c, name) == id)
                        return secret + name;
                }
                catch (ActFailed) { } // two elements have it
            return secret;
        }

        void PvStepKeep(string t, JsonElement r, string res, Dictionary<string, string> names)
        {
            var list = PvStepsOf(f, Session);
            if (list == null || !res.StartsWith("{\"ok\":true"))
                return;
            foreach (string line in PreviewSteps.Commands(t, r, names))
                if (list.Count < MaxSavedSteps)
                    list.Add(line);
        }
    }

    readonly Dictionary<int, List<string>> pvSteps = new Dictionary<int, List<string>>(); // by session, while they are kept
}
