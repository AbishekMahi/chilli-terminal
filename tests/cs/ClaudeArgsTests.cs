using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

// Which Claude options may reach a command line, and how a first message is quoted (app\ClaudeArgs.cs).
static class ClaudeArgsTests
{
    // how the page quotes a first message (launchers.js psq): every PowerShell quote char -> ''
    static string PagePsq(string s)
    {
        var sb = new StringBuilder("'");
        foreach (char c in s)
            sb.Append("'‘’‚‛".IndexOf(c) >= 0 ? "''" : c.ToString());
        return sb.Append('\'').ToString();
    }

    // PowerShell single-quoted string scan: any of ' U+2018 U+2019 U+201A U+201B is a quote; two in a row are a literal.
    // True when the text from the first quote is exactly one quoted string that ends at the last character.
    static bool OneQuotedString(string s)
    {
        int q = s.IndexOfAny("'‘’‚‛".ToCharArray());
        if (q < 0)
            return true;
        for (int i = q + 1; i < s.Length; i++)
        {
            if (!ClaudeArgs.IsQuote(s[i]))
                continue;
            if (i + 1 < s.Length && ClaudeArgs.IsQuote(s[i + 1]))
            {
                i++;
                continue;
            }
            return i == s.Length - 1;
        }
        return false;
    }

    public static void Run(Action<string, Func<bool>> T)
    {
        // Claude options allow-list (app\ClaudeArgs.cs)
        foreach (
            var ok in new[]
            {
                "",
                "--model opus",
                "--model claude-opus-4.5 --permission-mode plan",
                "--resume",
                "--continue",
                "--resume 0f8fad5b-d9cb-469f-a165-70867728950e",
                "--model opus 'Review my changes'",
                "'it''s a test'",
                "--permission-mode acceptEdits 'hi'",
            }
        )
            T("ClaudeArgs ok " + ok, () => ClaudeArgs.Ok(ok));
        foreach (
            var bad in new[]
            {
                "; calc",
                "--dangerously-skip-permissions",
                "--model a&calc",
                "--model",
                "--permission-mode bypassPermissions",
                "--resume ../../x",
                "--resume 0f8fad5b; calc",
                "'unterminated",
                "'a' ; calc",
                "--model opus $(calc)",
                "--model opus\r\ncalc",
                "'x' 'y'",
                "--settings x.json",
                // typographic quotes are PowerShell quotes too: they must not end the string early
                "'a’; calc; ‘'",
                "'a‘ ; calc'",
                "'a‚;calc;‛'",
                "’x’ ; calc",
                "--model opus’; calc",
                // control characters, backtick, subexpressions, separators in the options part
                "'line1\r\nline2'",
                "'a\u0000b'",
                "'a\u0085b'",
                "--model `calc",
                "--model op`us",
                "--model $env:x",
                "--model (calc)",
                "--model {x}",
                "--model a|b",
                "--model a>b",
                // lookalikes of option names and quotes
                "––model opus",
                "＇x＇; calc",
                "--model opus 'a' 'b'",
                "'a''",
                new string('x', 40000),
            }
        )
            T("ClaudeArgs refuses " + JsonSerializer.Serialize(bad.Length > 60 ? bad.Substring(0, 60) : bad), () => !ClaudeArgs.Ok(bad));
        T(
            "ClaudeArgs.IsGuid",
            () => ClaudeArgs.IsGuid("0f8fad5b-d9cb-469f-a165-70867728950e") && !ClaudeArgs.IsGuid("0f8fad5b-d9cb-469f-a165-70867728950e;x")
        );
        T("ClaudeArgs: a fullwidth quote is plain text inside the message", () => ClaudeArgs.Rebuild("'＇; calc'") == "'＇; calc'");

        // hostile first messages, quoted the page's way: the rebuilt line keeps them as one quoted string
        var hostile = new[]
        {
            "it's",
            "a’; calc; ‘b",
            "‚$(calc)‛",
            "x'; Start-Process calc; '",
            "'' ; calc ; ''",
            "`$x `n",
            "a‘’‚‛b",
            "nested 'single' and ‘curly’ quotes" /* Double quotes are refused now */
            ,
            "வணக்கம்",
            new string('’', 200),
            "end with quote'",
        };
        var rebuilt = new List<string>();
        foreach (var h in hostile)
        {
            string r = ClaudeArgs.Rebuild("--model opus " + PagePsq(h));
            rebuilt.Add(r);
            T(
                "ClaudeArgs hostile message stays one quoted string: " + JsonSerializer.Serialize(h.Length > 40 ? h.Substring(0, 40) : h),
                () => r != null && r.StartsWith("--model opus '") && OneQuotedString(r)
            );
        }
        T(
            "ClaudeArgs.Psq doubles every quote char",
            () => OneQuotedString(ClaudeArgs.Psq("a'b‘c’d‚e‛f")) && ClaudeArgs.Psq("a’b") == "'a''b'"
        );
        // real PowerShell parser: each rebuilt line is the command plus exactly 3 arguments, the last a single-quoted string
        T("ClaudeArgs: PowerShell parses each hostile line as claude + 3 plain arguments", () => PsCheck(rebuilt, hostile));
        HostileMessages(T);
    }

    static void HostileMessages(Action<string, Func<bool>> T)
    {
        // The message must not become a claude flag
        foreach (
            var m in new[]
            {
                "'--dangerously-skip-permissions'",
                "'--permission-mode=bypassPermissions'",
                "' --add-dir C:\\'",
                "'-p hi'",
                "'\u2010\u2010dangerously-skip-permissions'",
                "'\u2212x'",
            }
        )
            T(
                "first message: refuses a first message that looks like a flag: " + m,
                () => ClaudeArgs.Rebuild(m) == null && ClaudeArgs.Rebuild("--model opus " + m) == null
            );
        // Characters cmd.exe / legacy argument passing treat specially (claude.cmd shim, Windows PowerShell 5.1)
        foreach (
            var m in new[] { "'x\" & calc & \"y'", "'a&calc'", "'a|calc'", "'a>out.txt'", "'a<in'", "'a^b'", "'%PATH%'", "'say \"hi\"'" }
        )
            T("first message: refuses cmd metacharacters in a first message: " + m, () => ClaudeArgs.Rebuild(m) == null);
        T(
            "first message: PromptProblem names the reason",
            () =>
                ClaudeArgs.PromptProblem("--x") != null
                && ClaudeArgs.PromptProblem("100% done") != null
                && ClaudeArgs.PromptProblem("Review my last commit") == null
        );
        // Normal messages still work (dashes inside, quotes, backticks, $ and ; are literal in a single-quoted string)
        foreach (
            var m in new[]
            {
                "'Review my last commit'",
                "'fix the build - then run tests'",
                "'it''s `npm test`; then $HOME'",
                "'use --verbose in the script'",
            }
        )
            T("first message: still accepts a normal first message: " + m, () => ClaudeArgs.Rebuild(m) != null);
        // Anchored regexes do not accept a trailing newline
        T(
            "IsGuid refuses a trailing newline",
            () => !ClaudeArgs.IsGuid("0f8fad5b-d9cb-469f-a165-70867728950e\n") && ClaudeArgs.IsGuid("0f8fad5b-d9cb-469f-a165-70867728950e")
        );
        T(
            "--resume with a newline-suffixed id is refused",
            () => ClaudeArgs.Rebuild("--resume 0f8fad5b-d9cb-469f-a165-70867728950e\n") == null
        );
    }

    static bool PsCheck(List<string> lines, string[] want)
    {
        string json = JsonSerializer.Serialize(lines);
        string script =
            "$l = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('"
            + Convert.ToBase64String(Encoding.UTF8.GetBytes(json))
            + "')) | ConvertFrom-Json; "
            + "foreach ($s in $l) { $t=$null; $e=$null; $a=[System.Management.Automation.Language.Parser]::ParseInput('claude ' + $s, [ref]$t, [ref]$e); "
            + "$st=$a.EndBlock.Statements; if ($e.Count -or $st.Count -ne 1 -or $st[0].PipelineElements.Count -ne 1) { 'BAD' } else { $c=$st[0].PipelineElements[0].CommandElements; "
            + "if ($c.Count -ne 4 -or $c[3].GetType().Name -ne 'StringConstantExpressionAst' -or $c[3].StringConstantType -ne 'SingleQuoted') { 'BAD' } else { [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($c[3].Value)) } } }";
        var psi = new ProcessStartInfo(
            "powershell.exe",
            "-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(script))
        )
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using (var p = Process.Start(psi))
        {
            var outp = p.StandardOutput.ReadToEnd().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            p.WaitForExit();
            if (outp.Length != want.Length)
            {
                Console.WriteLine("  ps lines " + outp.Length);
                return false;
            }
            for (int i = 0; i < want.Length; i++)
            {
                if (outp[i] == "BAD")
                {
                    Console.WriteLine("  ps BAD " + i);
                    return false;
                }
                string v = Encoding.UTF8.GetString(Convert.FromBase64String(outp[i]));
                // the page turns every quote char into ''; PowerShell reads that back as one '
                string expect = new StringBuilder(want[i])
                    .Replace('‘', '\'')
                    .Replace('’', '\'')
                    .Replace('‚', '\'')
                    .Replace('‛', '\'')
                    .ToString();
                if (v != expect)
                {
                    Console.WriteLine("  ps value " + i + " " + JsonSerializer.Serialize(v));
                    return false;
                }
            }
            return true;
        }
    }
}
