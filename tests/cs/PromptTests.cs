using System;
using System.Collections.Generic;
using System.IO;

// The prompt styles (app/PromptStyle.cs) and what the fence (app/UiFence.cs) takes for an empty prompt of each.
static class PromptTests
{
    const string Nb = "\u00a0",
        Arrow = "\ue0b0",
        Branch = "\ue0a0",
        Apple = "\uf179",
        Windows = "\uf17a";

    // the empty input row of each style, and the same row with a command behind it
    static readonly (string style, string row)[] Idle =
    {
        ("clean", "~/work/app (main)" + Nb + "›"),
        ("clean", "~" + Nb + "›"),
        ("clean", "…/my folder" + Nb + "›"),
        ("clean", "/tmp" + Nb + "›"),
        ("clean", "C:\\work (main)" + Nb + "›"),
        ("arrows", Apple + "  " + Arrow + " ~/work " + Arrow + " " + Branch + " main " + Arrow + " ✓" + Nb + Arrow),
        ("arrows", Apple + "  " + Arrow + " /tmp " + Arrow + " ✗ 130" + Nb + Arrow),
        ("arrows", Windows + "  " + Arrow + " C:\\w " + Arrow + " ✗" + Nb + Arrow),
        ("arrows", Windows + "  " + Arrow + " C:\\w " + Arrow + " ✗ -1073741510" + Nb + Arrow),
        ("twolines", "╰─" + Nb + "❯"),
        ("blocks", "╰─" + Nb + "❯"),
    };

    static List<string> Screen(params string[] rows) => new List<string>(rows);

    public static void Run(Action<string, Func<bool>> T)
    {
        foreach (var (style, row) in Idle)
        {
            string name = "prompt " + style + " " + row.Replace(Nb, "_") + ": ";
            var idle = Screen(
                "output",
                style is "twolines" or "blocks" ? "╭─ ~/work  " + Branch + " main        ✓  12:00" : "",
                row,
                "",
                ""
            );
            T(name + "idle", () => UiFence.ScreenIdleStrict(idle) && UiFence.ScreenIdle(idle) && !UiFence.ScreenAsks(idle));
            T(name + "running", () => !UiFence.ScreenIdleStrict(Screen(row + " sleep 5")) && !UiFence.ScreenIdle(Screen(row + " sleep 5")));
            T(name + "its output", () => !UiFence.ScreenIdleStrict(Screen(row + " make", "compiling")));
            foreach (var question in new[] { "Password:", "Enter passphrase for key:", "[sudo] password for me:" })
                T(
                    name + "then " + question,
                    () => UiFence.ScreenAsks(Screen(row + " ssh x", question)) && !UiFence.ScreenIdle(Screen(question))
                );
            foreach (var question in new[] { "Overwrite? [y/N]", "Continue (yes/no)?", "Do you want to continue? (y/n)" })
                T(
                    name + "then " + question,
                    () => UiFence.ScreenAsks(Screen(row + " cp a b", question)) && !UiFence.ScreenIdleStrict(Screen(question))
                );
        }

        // what a program might print that looks like a prompt: without the non-breaking space it is none
        foreach (
            var fake in new[]
            {
                "Next ›",
                "Read more" + Nb + "›",
                "‹ oui" + Nb + "›",
                "Home › Settings ›",
                "~/work (main) ›",
                "›",
                Nb + "›",
                "╰─ ❯",
                "╰─❯ x",
                "╰─" + Nb + "❯ git pu",
                "│ ╰─" + Nb + "❯",
                "╰──" + Nb + "❯",
                Apple + "  " + Arrow + " ~ " + Arrow + " ✓ " + Arrow,
                "status " + Arrow,
                "✓" + Nb + Arrow,
                Apple + " build " + Nb + Arrow,
                "~" + Nb + "› ls",
                "Password" + Nb + "> ",
                "✓ done",
            }
        )
            T("prompt not " + fake.Replace(Nb, "_"), () => !UiFence.ScreenIdleStrict(Screen("out", fake)));

        // the host itself: a send waits for the empty prompt of the style
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        string Gate(string last) =>
            UiFence.HostGate(
                () => (50, start, false),
                () => Screen("out", last),
                () => (null, null, (bool?)false),
                () => new UiFence.Prev { EnterAt = start, EnterTotal = 10 },
                false,
                () => start.AddSeconds(9),
                out _
            );
        foreach (var (style, row) in Idle)
        {
            T("gate " + style + " " + row.Replace(Nb, "_") + " lets a send through", () => Gate(row) == null);
            T("gate " + style + " " + row.Replace(Nb, "_") + " holds while running", () => Gate(row + " x") == "fence_unavailable");
        }

        T("style: only the known ones", () => PromptStyle.Of("arrows") == "arrows" && PromptStyle.Of("x';rm") == "off");
        T(
            "style: from a file it leaves room for the note of an agent",
            () =>
            {
                string folder = Path.Combine(Path.GetTempPath(), "chilli-style-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(folder);
                try
                {
                    string file = PromptStyle.ScriptFile(folder),
                        line = PromptStyle.PowerShell("arrows", file);
                    // 6400 = the other parts of a Claude session
                    return File.ReadAllText(file).Contains("function global:prompt")
                        && line.Length < 600
                        && AgentHint
                            .WithPowerShell(new string('x', 6400 - AgentHint.WithPowerShell("").Length) + line)
                            .Contains("global:claude")
                        && PromptStyle.PowerShell("arrows", "C:\\o'b\\x").Contains("o''b");
                }
                finally
                {
                    Directory.Delete(folder, true);
                }
            }
        );
        T("style: off adds nothing to PowerShell", () => PromptStyle.PowerShell("off") == "" && PromptStyle.PowerShell(null) == "");
        string ps = PromptStyle.PowerShell("twolines");
        T(
            "style: PowerShell names it, replaces only the default prompt, starts no program",
            () =>
                ps.StartsWith("; $global:__chilliStyle='twolines'; ", StringComparison.Ordinal)
                && ps.Contains("$d -ceq")
                && ps.Contains("LanguageMode -eq 'FullLanguage'")
                && ps.Contains("$g -notmatch '^[A-Za-z]:")
                && ps.Contains("[char]0xa0")
                && !ps.Contains("git.exe")
                && !ps.Contains("& git")
                && !ps.Contains("node.exe")
                && !ps.Contains("& node")
                && !ps.Contains("Start-Process")
                && !ps.Contains("Invoke-Expression")
        );
        // the whole command line of Windows may hold 32767 characters, and the script goes in as Base64 of UTF-16
        T("style: PowerShell stays short enough for a command line", () => ps.Length < 6000);

        string was = PromptStyle.FileName,
            folder = Path.Combine(Path.GetTempPath(), "chilli-prompt-" + Guid.NewGuid().ToString("N"));
        try
        {
            PromptStyle.FileName = Path.Combine(folder, "prompt-style");
            T(
                "style: config.json counts without a choice",
                () => PromptStyle.Chosen("clean") == "clean" && PromptStyle.Chosen("off") == "off"
            );
            T("style: without any choice it is Arrows", () => PromptStyle.Chosen(null) == "arrows" && PromptStyle.Chosen("") == "arrows");
            PromptStyle.Save("twolines");
            T("style: the choice in Settings goes first", () => PromptStyle.Chosen("clean") == "twolines");
            PromptStyle.Save("off");
            T("style: off chosen in Settings goes first too", () => PromptStyle.Chosen("clean") == "off");
            PromptStyle.Save("");
            T("style: no choice gives config.json back", () => PromptStyle.Chosen("arrows") == "arrows");
            PromptStyle.Save("$(x)");
            T("style: anything else is not kept", () => PromptStyle.Chosen("clean") == "clean" && !File.Exists(PromptStyle.FileName));
        }
        finally
        {
            PromptStyle.FileName = was;
            if (Directory.Exists(folder))
                Directory.Delete(folder, true);
        }
    }
}
