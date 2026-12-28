using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

// Requests: what the first start was asked to do, what a second start (chilli.cmd, Explorer) hands over, and the "Open with
// Chilli" entry of Explorer.
partial class MainForm
{
    const int MaxRequestChars = 262144,
        RequestWaitMs = 3000,
        PipeRetryMs = 200;

    void StartPipeServer()
    {
        var thread = new Thread(() =>
        {
            while (true)
                try
                {
                    TakeRequest();
                }
                catch
                {
                    Thread.Sleep(PipeRetryMs);
                }
        });
        thread.IsBackground = true;
        thread.Start();
    }

    void TakeRequest()
    {
        using (var pipe = Pipes.Server(Profile.OpenPipe))
        {
            pipe.WaitForConnection();
            using (var reader = new StreamReader(pipe, Encoding.UTF8))
            {
                var reading = Task.Run(() => reader.ReadLine());
                if (!reading.Wait(RequestWaitMs))
                {
                    pipe.Dispose(); // a program that says nothing must not hold up the next start
                    return;
                }
                string line = reading.Result ?? "{}";
                if (line.Length > MaxRequestChars)
                    return;
                var request = JsonSerializer.Deserialize<Req>(line) ?? new Req();
                BeginInvoke(() =>
                {
                    Reveal();
                    TakeOrKeep(request);
                });
            }
        }
    }

    void TakeOrKeep(Req request)
    {
        if (restored)
            HandleReq(request);
        else
            pending.Add(request);
    }

    void PostAction(string name, string split = null)
    {
        if (split == null)
            PostNow(new { t = "action", name });
        else
            PostNow(
                new
                {
                    t = "action",
                    name,
                    split,
                }
            );
    }

    // atStartup = the request this window was started with: a plain shell is then only opened if no saved session came back
    void HandleReq(Req r, bool atStartup = false)
    {
        foreach (string file in r.files)
            if (SafePath.IsPlainFilePath(file) && Directory.Exists(file))
                PostAction("open:" + file); // the folder view of this window
            else
                OpenPath(file, null);
        if (r.shot != null)
        {
            SavePicture(r.shot);
            return;
        }
        string split = LaunchArgs.SplitValue(r.split); // checked again: the request may come from another program
        if (r.splitBad)
            PostToast("--split takes right or down: opened as a normal tab");
        if (!string.IsNullOrEmpty(r.action))
        {
            PostAction(r.action, split);
            return;
        }
        bool special = r.claude || !string.IsNullOrEmpty(r.cwd) || split != null;
        if (special || (!r.raise && r.files.Count == 0))
            OpenTab(r, split, atStartup && !special);
    }

    void OpenTab(Req r, string split, bool initial)
    {
        // The first message travels in "args" as one quoted text, every quote doubled. NewSession takes it off again and it is
        // typed once Claude runs: it never reaches a command line.
        string args = string.IsNullOrEmpty(r.prompt)
            ? ""
            : "'" + Regex.Replace(r.prompt, "['\u2018\u2019\u201A\u201B]", m => m.Value + m.Value) + "'";
        string kind = r.claude ? "claude" : "shell",
            cwd = r.cwd ?? "",
            name = r.name ?? "";
        if (split == null)
            PostNow(
                new
                {
                    t = "newTab",
                    kind,
                    cwd,
                    name,
                    args,
                    initial,
                }
            );
        else
            PostNow(
                new
                {
                    t = "newTab",
                    kind,
                    cwd,
                    name,
                    args,
                    initial,
                    split,
                }
            );
    }

#if !MAC
    // ---------------- "Open with Chilli" in Explorer: folders and the background of a folder, for this user only ----------------
    static readonly string[] ShellKeys =
    {
        @"Software\Classes\Directory\shell\Chilli",
        @"Software\Classes\Directory\Background\shell\Chilli",
    };
    static readonly string[] ShellFolder = { "%1", "%V" }; // how Explorer names the folder in each of them

    static bool ShellMenuOn()
    {
        try
        {
            using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ShellKeys[0] + @"\command"))
                return key != null;
        }
        catch
        {
            return false;
        }
    }

    static void SetShellMenu(bool on)
    {
        try
        {
            string exe = InstallPaths.PublicExe(Application.ExecutablePath); // a path that stays right after an update
            for (int i = 0; i < ShellKeys.Length; i++)
            {
                if (!on)
                {
                    Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(ShellKeys[i], false);
                    continue;
                }
                using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(ShellKeys[i]))
                using (var command = key.CreateSubKey("command"))
                {
                    key.SetValue("", "Open with Chilli");
                    key.SetValue("Icon", "\"" + exe + "\",0");
                    command.SetValue("", "\"" + exe + "\" --cwd \"" + ShellFolder[i] + "\"");
                }
            }
        }
        catch { } // the page asks how it is set now, and shows that
    }
#else
    // Explorer's entry is a switch in Chilli; Finder's is a service of the app (Info.plist), with its switch in System Settings.
    // What macOS hands over takes the same way as a second start.
    internal void TakeFromMac(Req request)
    {
        Reveal();
        TakeOrKeep(request);
    }

    static bool ShellMenuOn()
    {
        return false;
    }

    static void SetShellMenu(bool on) { }
#endif
}
