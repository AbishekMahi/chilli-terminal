using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

// The window part of "My machines": messages between the page (web/machines.js) and app/MachineHub.cs. Only Chilli's own page
// can use them. The tabs of other machines live in this window and not in the session host, so chilli-cli never sees them,
// and the pipe for agents refuses their numbers.
partial class MainForm
{
    const int MachListDelayMs = 100,
        MachOnlineMs = 2000,
        MachProgressMs = 200,
        MaxUpload = 500;
    const string AppPage = "https://app.term/";

    MachineHub machHub;
    readonly HashSet<int> machTabs = new HashSet<int>();
    long machPosted; // counts the changes of the list
    MachineHub Mach
    {
        get
        {
            if (machHub != null)
                return machHub;
            var h = new MachineHub(
                Environment.ProcessPath,
                Path.Combine(Profile.RoamingDir, "machines.json"),
                Path.Combine(Profile.LocalDir, "machines")
            );
            // A test profile never reads the ssh settings of the user.
            if (Profile.Name.Length > 0)
                h.ConfigFile = Environment.GetEnvironmentVariable("CHILLI_SSH_CONFIG") ?? "none";
            h.Ask = q =>
                MachPost(
                    new
                    {
                        t = "mach",
                        op = "ask",
                        rid = q.Rid,
                        mid = q.M.id,
                        name = q.M.name,
                        address = q.M.Address,
                        kind = q.Kind,
                        fingerprint = q.Fingerprint,
                        keyType = q.KeyType,
                        text = q.Text,
                        retry = q.Retry,
                    }
                );
            h.AskGone = rid =>
                MachPost(
                    new
                    {
                        t = "mach",
                        op = "askGone",
                        rid,
                    }
                );
            h.Output = (id, s) =>
            {
                outQ.Enqueue(Tuple.Create('O', id, s));
                Schedule();
            };
            // Through the queue of the output, so that both arrive in order.
            h.StateIs = (id, state, text) =>
            {
                outQ.Enqueue(
                    Tuple.Create(
                        'm',
                        id,
                        JsonSerializer.Serialize(
                            new
                            {
                                t = "mach",
                                op = "state",
                                id,
                                state,
                                text,
                            }
                        )
                    )
                );
                Schedule();
            };
            h.Changed = MachPostList;
            System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += (s, e) =>
            {
                if (!closing)
                    h.NetworkBack();
            };
            FormClosing += (s, e) =>
            {
                if (closing)
                    h.Dispose();
            };
            return machHub = h;
        }
    }

    void MachPost(object o)
    {
        if (!closing)
            PostLater(o);
    }

    // Agents get no picture of the window while a tab of another machine exists.
    internal bool MachShown
    {
        get
        {
            lock (machTabs)
                return machTabs.Count > 0;
        }
    }
    bool MachLosesWork => machHub != null && machHub.LosesWork;

    // Sends the list once after a burst of changes.
    void MachPostList()
    {
        long n = Interlocked.Increment(ref machPosted);
        Task.Delay(MachListDelayMs)
            .ContinueWith(_ =>
            {
                if (n == Interlocked.Read(ref machPosted) && !closing)
                    PostLater(MachList());
            });
    }

    // Never holds keys, passphrases or fingerprints.
    object MachList()
    {
        var h = machHub;
        if (h == null)
            return new
            {
                t = "mach",
                op = "list",
                machines = new object[0],
            };
        return new
        {
            t = "mach",
            op = "list",
            missing = h.Missing,
            machines = h.All()
                .Select(m => new
                {
                    m.id,
                    m.name,
                    address = m.Address,
                    m.user,
                    m.key,
                    m.access,
                    m.tmux,
                    m.system,
                    hasKey = h.HasKey(m.id),
                    unlocked = h.Unlocked(m.id),
                    connected = h.Connected(m.id),
                    trusted = h.Trusted(m.id),
                })
                .ToList(),
        };
    }

    static string MachErr(Exception e)
    {
        return e is MachineError || e is SftpError ? e.Message
            : e is AggregateException a && a.InnerException != null ? MachErr(a.InnerException)
            : e is UnauthorizedAccessException || e is IOException ? e.Message
            : "It did not work (" + e.GetType().Name + ").";
    }

    static string MachKind(Exception e)
    {
        return e is MachineError m ? m.Kind : "";
    }

    void OnMachineMsg(JsonElement r)
    {
        if (!uiMsgFromApp)
            return;
        string S(string k, int max = 4096)
        {
            return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String && v.GetString().Length <= max
                ? v.GetString()
                : null;
        }
        int N(string k)
        {
            return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int x) ? x : 0;
        }
        string op = S("op", 20),
            id = S("mid", 8);
        var h = Mach;
        int rid = N("rid"),
            era = h.EraOf(id); // a Lock after this message ends the work that it asks for
        void Go(Action a, Action<string, string> fail)
        {
            Task.Run(() =>
            {
                try
                {
                    a();
                }
                catch (Exception e)
                {
                    fail(MachErr(e), MachKind(e));
                }
            });
        }
        void Done(string err, string kind = null, object data = null)
        {
            if (op != "hosts" && op != "home")
                MachPost(MachList());
            MachPost(
                new
                {
                    t = "mach",
                    op = "done",
                    rid,
                    error = err,
                    kind,
                    data,
                }
            );
        }
        switch (op)
        {
            case "list":
                Post(JsonSerializer.Serialize(MachList()));
                break;
            case "answer":
                h.Answer(rid, S("text", 1000));
                break;
            case "online":
                foreach (var m in h.All())
                    Task.Run(
                        () =>
                            MachPost(
                                new
                                {
                                    t = "mach",
                                    op = "online",
                                    mid = m.id,
                                    online = MachineHub.Online(m, MachOnlineMs),
                                }
                            )
                    );
                break;
            case "hosts":
                Go(() => Done(null, null, SshConfig.Hosts(MachSshConfig())), (e, k) => Done(null, null, new string[0]));
                break;
            case "add":
            {
                var m = new Machine
                {
                    name = S("name", 200),
                    host = S("host", 300)?.Trim(),
                    user = S("user", 100)?.Trim(),
                    port = N("port"),
                    alias = S("alias", 200),
                    key = S("key", 10) ?? "chilli",
                    access = S("access", 10) ?? "full",
                };
                string why = h.Add(m);
                Done(why, null, why == null ? new { m.id } : null);
                break;
            }
            case "makeKey":
            {
                string p = S("pass", 1000);
                Go(
                    () =>
                    {
                        h.MakeKey(id, p);
                        Done(null);
                    },
                    (e, k) => Done(e, k)
                );
                break;
            }
            case "setup":
                Go(
                    () =>
                    {
                        var m = h.Get(id);
                        string pub = m == null ? null : h.Pub(id);
                        if (pub == null)
                        {
                            Done("Make a key for this machine first.");
                            return;
                        }
                        string script = null;
                        if (m.access == "folders")
                        {
                            var f = (S("folders") ?? "").Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
                            string why = MachineSetup.FolderProblem(m.user, f);
                            if (why != null)
                            {
                                Done(why);
                                return;
                            }
                            script = MachineSetup.FolderScript(m.user, f, pub);
                        }
                        Done(
                            null,
                            null,
                            new
                            {
                                line = MachineSetup.KeyLine(pub),
                                add = MachineSetup.AddCommand(pub),
                                script,
                            }
                        );
                    },
                    (e, k) => Done(e, k)
                );
                break;
            case "home":
                Go(
                    () =>
                    {
                        string q = h.Files(id, true, era).RealPath(".");
                        if (!RemotePath.Parse(RemotePath.Make(id, q), out _, out q))
                            q = "/";
                        Done(null, null, new { path = RemotePath.Make(id, q) });
                    },
                    (e, k) => Done(e, k)
                );
                break;
            case "check":
                Go(
                    () =>
                    {
                        var c = h.Check(id, era);
                        Done(
                            null,
                            null,
                            new
                            {
                                system = c.System,
                                tmux = c.Tmux,
                                limit = c.Limit,
                                running = c.Running,
                            }
                        );
                    },
                    (e, k) => Done(e, k)
                );
                break;
            case "rename":
                Done(h.Rename(id, S("name", 200) ?? ""));
                break;
            case "remove":
                Go(
                    () =>
                    {
                        var m = h.Get(id);
                        string line = m != null && m.key == "chilli" ? MachineSetup.RemoveCommand(m) : null;
                        h.Remove(id);
                        Done(null, null, new { line });
                    },
                    (e, k) => Done(e, k)
                );
                break;
            case "forget":
                Go(
                    () =>
                    {
                        h.ForgetIdentity(id);
                        Done(null);
                        MachPostList();
                    },
                    (e, k) => Done(e, k)
                );
                break;
            case "lock":
                Go(
                    () =>
                    {
                        h.Lock(id);
                        Done(null);
                    },
                    (e, k) => Done(e, k)
                );
                break;
            case "end":
            {
                string slot = S("slot", 6);
                Go(
                    () =>
                    {
                        h.EndRemote(id, slot, era);
                        Done(null);
                    },
                    (e, k) => Done(e, k)
                );
                break;
            }
            case "open":
            {
                int tab = N("id");
                if (!MachineIds.Is(tab))
                    break;
                lock (machTabs)
                    machTabs.Add(tab);
                try
                {
                    h.Open(tab, id, S("slot", 6), N("cols"), N("rows"));
                }
                catch (Exception e)
                {
                    h.StateIs(tab, "stopped", MachErr(e));
                }
                break;
            }
            case "close":
                lock (machTabs)
                    machTabs.Remove(N("id"));
                h.Close(N("id"));
                break;
            case "tabs": // the page was loaded again; tabs that it does not have any more end
            {
                var keep = new HashSet<int>();
                if (r.TryGetProperty("ids", out var iv) && iv.ValueKind == JsonValueKind.Array)
                    foreach (var x in iv.EnumerateArray())
                        if (x.TryGetInt32(out int i))
                            keep.Add(i);
                List<int> gone;
                lock (machTabs)
                {
                    gone = machTabs.Where(x => !keep.Contains(x)).ToList();
                    machTabs.IntersectWith(keep);
                }
                foreach (int g in gone)
                    h.Close(g);
                break;
            }
            case "download":
                MachDownload(S("path"));
                break;
            case "upload":
                MachUpload(S("path"), null);
                break;
            case "stop":
                machStop = true;
                break;
        }
    }

    static string MachSshConfig()
    {
        string f =
            Profile.Name.Length > 0
                ? Environment.GetEnvironmentVariable("CHILLI_SSH_CONFIG")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh", "config");
        if (string.IsNullOrEmpty(f) || !File.Exists(f) || new FileInfo(f).Length > 1024 * 1024)
            return "";
        return File.ReadAllText(f);
    }

    // ---- Explorer and viewer: "ssh:<machine>:/path" ----

    // Lists, reads or saves a file of another machine. False when the path is a local one.
    bool MachRoute(string t, string path, JsonElement r)
    {
        if (path == null || !path.StartsWith("ssh:", StringComparison.Ordinal))
            return false;
        if (!uiMsgFromApp)
            return true;
        int rid = r.TryGetProperty("rid", out var rv) && rv.TryGetInt32(out int x) ? x : 0;
        bool F(string k)
        {
            return r.TryGetProperty(k, out var v)
                && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) && n == 1);
        }
        string S(string k)
        {
            return r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
        }
        string text = S("text"),
            enc = S("enc"),
            eol = S("eol"),
            hash = S("hash");
        bool tail = F("tail"),
            edit = F("edit"),
            force = F("force"),
            user = F("user"); // a click or key asked for it; without one only an open connection is used
        var h = Mach;
        int era = RemotePath.Parse(path, out string mid0, out _) ? h.EraOf(mid0) : 0;
        Task.Run(() =>
        {
            try
            {
                if (!RemotePath.Parse(path, out string mid, out string p))
                    throw new MachineError("path", "This path cannot be used.");
                for (int go = 0; ; go++)
                {
                    try
                    {
                        var c = h.Files(mid, user, era);
                        if (t == "ls")
                        {
                            var items = MachineFiles.List(c, p, out bool more);
                            MachPost(
                                new
                                {
                                    t = "ls",
                                    rid,
                                    path,
                                    items,
                                    more,
                                }
                            );
                        }
                        else if (t == "read")
                        {
                            var o = MachineFiles.Read(c, path, p, tail, edit);
                            o.rid = rid;
                            MachPost(o);
                        }
                        else
                        {
                            string err = MachineFiles.Write(c, p, text, enc, eol, hash, force, out string nh);
                            MachPost(
                                new
                                {
                                    t = "saved",
                                    rid,
                                    path,
                                    ok = err == null,
                                    error = err,
                                    hash = nh,
                                }
                            );
                        }
                        return;
                    }
                    // The open connection was dead: once more on a new one, but never for a save.
                    catch (SftpError e) when (e.Code == SftpError.Lost && go == 0 && t != "write") { }
                }
            }
            catch (Exception e)
            {
                string m = MachErr(e);
                if (t == "ls")
                    MachPost(
                        new
                        {
                            t = "ls",
                            rid,
                            path,
                            items = new object[0],
                            error = m,
                            kind = MachKind(e),
                        }
                    );
                else if (t == "read")
                    MachPost(
                        new
                        {
                            t = "file",
                            rid,
                            path,
                            kind = "err",
                            code = MachKind(e) == "ask" ? "ask" : null,
                            error = m,
                        }
                    );
                else
                    MachPost(
                        new
                        {
                            t = "saved",
                            rid,
                            path,
                            ok = false,
                            error = m + (e is SftpError s && s.Code == SftpError.Lost ? " Your text is still here; save again." : ""),
                        }
                    );
            }
        });
        return true;
    }

    // ---- Download and upload. The user picks the local file in a dialog; the page never names one. ----

    volatile bool machStop;
    int machBusy;

    void MachProgress(string text, long done, long total, bool end, bool ok = true)
    {
        MachPost(
            new
            {
                t = "mach",
                op = "progress",
                text,
                done,
                total,
                end,
                ok,
            }
        );
    }

    Action<long> MachTick(string name, long total)
    {
        long last = 0;
        return n =>
        {
            long now = Environment.TickCount64;
            if (now - last < MachProgressMs)
                return;
            last = now;
            MachProgress(name, n, total, false);
        };
    }

    void MachDownload(string path)
    {
        if (!RemotePath.Parse(path, out string mid, out string p) || p == "/")
            return;
        int era = Mach.EraOf(mid);
        string to;
        using (
            var d = new SaveFileDialog
            {
                FileName = RemotePath.WindowsName(RemotePath.Leaf(p)),
                Title = "Download from the machine",
                OverwritePrompt = true,
                AddExtension = false,
                Filter = "All files|*.*",
            }
        )
        {
            if (AskDialog(d) != DialogResult.OK)
                return;
            to = d.FileName;
        }
        MachRun(
            "Downloading " + RemotePath.Leaf(p),
            () =>
            {
                var c = Mach.Files(mid, true, era);
                var st = c.Stat(p);
                if (!st.IsFile)
                    throw new MachineError("file", "Only files can be downloaded, one at a time.");
                MachineFiles.Download(c, p, to, MachTick("Downloading " + RemotePath.Leaf(p), st.Size), () => machStop, st.Size);
                return "Downloaded " + RemotePath.Leaf(p);
            }
        );
    }

    void MachUpload(string dir, IList<string> files)
    {
        if (!RemotePath.Parse(dir, out string mid, out string p))
            return;
        int era = Mach.EraOf(mid);
        if (files == null)
            using (
                var d = new OpenFileDialog
                {
                    Multiselect = true,
                    CheckFileExists = true,
                    Title = "Upload to the machine",
                }
            )
            {
                if (AskDialog(d) != DialogResult.OK)
                    return;
                files = d.FileNames;
            }
        files = files.Where(File.Exists).Take(MaxUpload).ToList();
        if (files.Count == 0)
        {
            UiToast("Only files can be uploaded, not folders");
            return;
        }
        MachRun(
            "Uploading",
            () =>
            {
                var c = Mach.Files(mid, true, era);
                int n = 0;
                var taken = new List<string>();
                foreach (string f in files)
                {
                    string name = Path.GetFileName(f),
                        to = RemotePath.Join(p, name);
                    if (!RemotePath.Parse(RemotePath.Make(mid, to), out _, out to))
                        throw new MachineError("path", "This file name cannot be used: " + TextClean.Clean(name, 60));
                    bool Put(bool replace)
                    {
                        using (var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                            return c.Upload(s, to, replace, MachTick("Uploading " + name, s.Length), () => machStop);
                    }
                    if (Put(false))
                    {
                        n++;
                        continue;
                    }
                    var ans = DialogResult.No;
                    Invoke(new Action(() => ans = AskReplace("\"" + name + "\" is already on the machine. Replace it?")));
                    if (ans == DialogResult.Cancel)
                        break;
                    if (ans == DialogResult.Yes && Put(true))
                        n++;
                    else
                        taken.Add(name);
                }
                MachPost(
                    new
                    {
                        t = "mach",
                        op = "refresh",
                        path = dir,
                    }
                );
                return "Uploaded " + n + " file" + (n == 1 ? "" : "s") + (taken.Count > 0 ? ", skipped " + taken.Count : "");
            }
        );
    }

    void MachRun(string text, Func<string> work)
    {
        if (Interlocked.Exchange(ref machBusy, 1) == 1)
        {
            UiToast("Another upload or download is still running");
            return;
        }
        machStop = false;
        MachProgress(text, 0, 0, false);
        Task.Run(() =>
        {
            try
            {
                MachProgress(work(), 0, 0, true);
            }
            catch (Exception e)
            {
                MachProgress(MachErr(e), 0, 0, true, false);
            }
            finally
            {
                machBusy = 0;
            }
        });
    }

    // Input and size of the tabs of other machines, and files dropped on the explorer. True when it was handled here and must
    // not reach the session host.
    bool MachFrame(char k, string head, string body, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (k == 'U')
        {
            if ((e.Source ?? "").StartsWith(AppPage, StringComparison.Ordinal) && e.AdditionalObjects != null)
                MachUpload(body, e.AdditionalObjects.OfType<CoreWebView2File>().Select(f => f.Path).ToList());
            return true;
        }
        if (!int.TryParse(head, out int id) || !MachineIds.Is(id))
            return false;
        if (machHub == null || !(e.Source ?? "").StartsWith(AppPage, StringComparison.Ordinal))
            return true;
        if (k == 'I')
            machHub.Input(id, body);
        else if (k == 'A' && int.TryParse(body, out int n))
            machHub.Ack(id, n);
        else if (k == 'R')
        {
            var p = body.Split(',');
            if (p.Length == 2 && int.TryParse(p[0], out int c) && int.TryParse(p[1], out int w))
                machHub.Resize(id, c, w);
        }
        return true;
    }
}
