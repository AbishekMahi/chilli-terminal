using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

// chilli-cli system and chilli-cli info. "system" is answered by the window, which has the switch and knows the sessions.
// "info" is a card about this computer that this program reads by itself; it needs no window.
static partial class Cli
{
    const int DefaultColumns = 80,
        ThemeWaitMs = 1500,
        ShellSteps = 8,
        SampleMs = 200;

    static readonly string[] Shells = { "zsh", "bash", "fish", "sh", "nu", "pwsh", "powershell", "cmd", "tcsh", "ksh" };

    static int ShowSystem(List<string> a)
    {
        if (a.Count > 0)
            return Fail("bad_request", "unexpected argument: " + a[0]);
        string resp = WindowCall(new { op = "system" }, out string err, out string msg);
        if (resp == null)
            return Fail(err, msg);
        var r = UiCli.Normalize(resp);
        if (!r.Ok)
            return Fail(
                r.Code,
                r.Code == "disabled"
                    ? "switch on 'Let an agent control the window' and 'Let an agent see system usage' in Settings > System"
                    : r.Message
            );
        Console.WriteLine(json ? r.Line : SystemStats.Text(r.Data, x => UiCli.Clean(x, 120)));
        return 0;
    }

    static int ShowInfo(List<string> a)
    {
        bool name = a.Remove("--name");
        if (a.Count > 0)
            return Fail("bad_request", "unexpected argument: " + a[0]);
        var before = SystemReader.CpuTicks();
        System.Threading.Thread.Sleep(SampleMs);
        var facts = new InfoCard.Facts
        {
            Title = name ? Environment.UserName + "@" + Environment.MachineName : null,
            Version = typeof(InfoCard).Assembly.GetName().Version?.ToString(3),
            Os = SystemReader.OsName(),
            Model = SystemReader.Model(),
            Graphics = SystemReader.Graphics(),
            Uptime = SystemReader.Uptime(),
            Shell = ShellName(),
            Theme = ThemeName(),
            Now = SystemReader.Now(before, SystemReader.CpuTicks()),
        };
        if (!name)
            facts.Now.Disks = facts.Now.Disks.ConvertAll(d => d with { Name = d.PublicName });
        int columns = Columns();
        bool colour = !Console.IsOutputRedirected && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NO_COLOR")) && Ansi();
        var lines = InfoCard.Render(facts, columns, colour && !json);
        Console.WriteLine(
            json
                ? JsonSerializer.Serialize(
                    new
                    {
                        ok = true,
                        error = (string)null,
                        data = string.Join("\n", lines),
                    }
                )
                : string.Join(Environment.NewLine, lines)
        );
        return 0;
    }

    static int Columns()
    {
        try
        {
            if (!Console.IsOutputRedirected && Console.WindowWidth > 0)
                return Console.WindowWidth;
        }
        catch (IOException) { } // no console
        return int.TryParse(Environment.GetEnvironmentVariable("COLUMNS"), out int n) && n > 0 ? n : DefaultColumns;
    }

    // the shell this was typed into: the nearest one above this program
    static string ShellName()
    {
        var all = MemInfo.Snapshot();
        var byId = new Dictionary<int, MemInfo.P>();
        foreach (var p in all)
            byId[p.Id] = p;
        int id = Environment.ProcessId;
        for (int i = 0; i < ShellSteps && byId.TryGetValue(id, out var me); i++, id = me.Parent)
        {
            string exe = me.Name ?? "";
            if (exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                exe = exe.Substring(0, exe.Length - 4);
            // the first is this program itself or the small script that starts it
            if (i > 0 && Array.IndexOf(Shells, exe.ToLowerInvariant()) >= 0)
                return exe;
        }
        string shell = Environment.GetEnvironmentVariable("SHELL");
        return string.IsNullOrEmpty(shell) ? null : Path.GetFileName(shell);
    }

    // Only the window knows the theme on screen, and it tells only while agents may control it. Else the card goes without.
    static string ThemeName()
    {
        string resp = PipeCall.Exchange(
            UiCli.PipeName(Profile.Name),
            "{\"op\":\"state\"}",
            ThemeWaitMs,
            ThemeWaitMs,
            UiCli.MaxReply,
            true,
            out var why,
            out _
        );
        if (why != PipeCall.Fail.None)
            return null;
        var r = UiCli.Normalize(resp);
        return
            r.Ok
            && r.Data.ValueKind == JsonValueKind.Object
            && r.Data.TryGetProperty("window", out var window)
            && window.ValueKind == JsonValueKind.Object
            && window.TryGetProperty("theme", out var theme)
            && theme.ValueKind == JsonValueKind.String
            ? UiCli.Clean(theme.GetString(), 60)
            : null;
    }

#if !MAC
    const int StdOutput = -11;
    const uint VirtualTerminal = 4;

    [DllImport("kernel32")]
    static extern IntPtr GetStdHandle(int which);

    [DllImport("kernel32")]
    static extern bool GetConsoleMode(IntPtr handle, out uint mode);

    [DllImport("kernel32")]
    static extern bool SetConsoleMode(IntPtr handle, uint mode);
#endif

    // an old Windows console shows colour codes as text until it is told to read them
    static bool Ansi()
    {
#if MAC
        return true;
#else
        IntPtr handle = GetStdHandle(StdOutput);
        return GetConsoleMode(handle, out uint mode) && SetConsoleMode(handle, mode | VirtualTerminal);
#endif
    }
}
