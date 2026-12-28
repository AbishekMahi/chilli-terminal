using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;

// Saved workspaces, window side (files: Snapshots.cs). {t:"ws", op:"list"|"save"|"open"|"delete"|"rename", rid, ...}
// gives {t:"ws", op, rid, ok, ...}.
// Everything runs beside the window thread, because a passphrase takes about a second. The passphrase is never logged
// or stored.
partial class MainForm
{
    // Also on open: a changed file can only hold what a clean save could.
    static Dictionary<string, object> WsClean(string json)
    {
        using (var d = JsonDocument.Parse(json))
            return WorkspaceStore.Clean(d.RootElement);
    }

    void OnWorkspaces(JsonElement r)
    {
        string op = r.TryGetProperty("op", out var o) && o.ValueKind == JsonValueKind.String ? o.GetString() : "";
        int rid = r.TryGetProperty("rid", out var rv) && rv.ValueKind == JsonValueKind.Number && rv.TryGetInt32(out int ri) ? ri : 0;
        string S(string k)
        {
            return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        }
        string id = S("id"),
            name = S("name"),
            pass = S("pass");
        // on save, the session ids of the page become the ids of the Claude conversations, which can be resumed
        string payload = null;
        if (op == "save" && r.TryGetProperty("data", out var data))
        {
            try
            {
                var tabs = new List<Dictionary<string, object>>();
                var p = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(data.GetRawText());
                if (p != null && p.TryGetValue("tabs", out var ta) && ta.ValueKind == JsonValueKind.Array)
                    foreach (var t in ta.EnumerateArray())
                    {
                        var d = JsonSerializer.Deserialize<Dictionary<string, object>>(t.GetRawText()) ?? new Dictionary<string, object>();
                        d.Remove("sid");
                        if (t.TryGetProperty("id", out var iv) && iv.ValueKind == JsonValueKind.Number && iv.TryGetInt32(out int tid))
                        {
                            lock (sids)
                                if (sids.TryGetValue(tid, out string sid))
                                    d["sid"] = sid;
                            // reopened without its model it would go on in the cloud, so only the folder is kept
                            // a workspace holds no account folder, so such a conversation would go on under another account
                            if (LocalFor(tid) != null || AccountOf(tid) != null)
                            {
                                d["kind"] = "shell";
                                d.Remove("sid");
                            }
                        }
                        d.Remove("id");
                        tabs.Add(d);
                    }
                var all = JsonSerializer.Deserialize<Dictionary<string, object>>(data.GetRawText()) ?? new Dictionary<string, object>();
                all["tabs"] = tabs;
                payload = JsonSerializer.Serialize(all);
            }
            catch
            {
                payload = null;
            }
        }
        Task.Run(() =>
        {
            try
            {
                switch (op)
                {
                    case "list":
                        PostLater(
                            new
                            {
                                t = "ws",
                                op,
                                rid,
                                ok = true,
                                items = WorkspaceStore.List(),
                            }
                        );
                        return;
                    case "save":
                    {
                        if (payload == null)
                            throw new WsError("bad_request", "nothing to save");
                        var clean = WsClean(payload);
                        string nid = WorkspaceStore.ValidId(id) ? id : WorkspaceStore.NewId();
                        string created = null;
                        try
                        {
                            if (WorkspaceStore.ValidId(id))
                                created = WorkspaceStore.ReadHeader(WorkspaceStore.Read(id), out _).created;
                        }
                        catch { }
                        var bytes = WorkspaceStore.Seal(
                            JsonSerializer.Serialize(clean),
                            name,
                            ((List<object>)clean["tabs"]).Count,
                            pass,
                            created
                        );
                        WorkspaceStore.Write(nid, bytes);
                        PostLater(
                            new
                            {
                                t = "ws",
                                op,
                                rid,
                                ok = true,
                                id = nid,
                                name = WorkspaceStore.CleanName(name),
                            }
                        );
                        return;
                    }
                    case "open":
                    {
                        string text = WorkspaceStore.Open(WorkspaceStore.Read(id), pass, out var h);
                        var clean = WsClean(text);
                        PostLater(
                            new
                            {
                                t = "ws",
                                op,
                                rid,
                                ok = true,
                                id,
                                name = WorkspaceStore.CleanName(h.name),
                                data = clean,
                            }
                        );
                        return;
                    }
                    case "rename":
                    {
                        string text = WorkspaceStore.Open(WorkspaceStore.Read(id), pass, out var h);
                        var clean = WsClean(text);
                        WorkspaceStore.Write(
                            id,
                            WorkspaceStore.Seal(
                                JsonSerializer.Serialize(clean),
                                name,
                                ((List<object>)clean["tabs"]).Count,
                                h.mode == "pass" ? pass : null,
                                h.created,
                                h.mode == "pass" ? h.iter : WorkspaceStore.MinIter
                            )
                        );
                        PostLater(
                            new
                            {
                                t = "ws",
                                op,
                                rid,
                                ok = true,
                                id,
                                name = WorkspaceStore.CleanName(name),
                            }
                        );
                        return;
                    }
                    case "delete":
                        WorkspaceStore.Delete(id);
                        PostLater(
                            new
                            {
                                t = "ws",
                                op,
                                rid,
                                ok = true,
                                id,
                            }
                        );
                        return;
                }
                throw new WsError("bad_request", "unknown workspace operation");
            }
            catch (WsError e)
            {
                PostLater(
                    new
                    {
                        t = "ws",
                        op,
                        rid,
                        ok = false,
                        code = e.Code,
                        error = e.Message,
                    }
                );
            }
            catch (Exception)
            {
                PostLater(
                    new
                    {
                        t = "ws",
                        op,
                        rid,
                        ok = false,
                        code = "failed",
                        error = "the workspace could not be read or written",
                    }
                );
            }
        });
    }
}
