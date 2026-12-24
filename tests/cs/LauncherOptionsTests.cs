using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

// --dangerously-skip-permissions and --add-dir <folder> from the user's own launchers only.
// Allowed/blocked matrix for ClaudeArgs.LauncherExtras, the strict Rebuild for every other path, the path guard for
// --add-dir and a real PowerShell parse of the built text (each folder arrives as exactly one argument, unchanged).
static class LauncherOptionsTests
{
    static readonly ClaudeArgs.Source L = ClaudeArgs.Source.Launcher;

    static string X(ClaudeArgs.Source s, bool skip, bool ack, IList<string> dirs, bool ps = true, Func<string, bool> ex = null)
    {
        return ClaudeArgs.LauncherExtras(s, skip, ack, dirs, ps, ex ?? (d => true), out _);
    }

    public static void Run(Action<string, Func<bool>> T)
    {
        string tmp = Path.Combine(Path.GetTempPath(), "chilli-lopts-" + Guid.NewGuid().ToString("N"));
        string a = Path.Combine(tmp, "setlist app"),
            b = Path.Combine(tmp, "tour-2027"),
            file = Path.Combine(tmp, "notes.txt");
        Directory.CreateDirectory(a);
        Directory.CreateDirectory(b);
        File.WriteAllText(file, "x");
        try
        {
            var none = new string[0];
            // Allowed from a launcher
            T("launcher options: nothing asked -> empty", () => X(L, false, false, none) == "");
            T("launcher options: skip with ack from a launcher", () => X(L, true, true, none) == " --dangerously-skip-permissions");
            T(
                "launcher options: one real folder (Directory.Exists)",
                () => ClaudeArgs.LauncherExtras(L, false, false, new[] { a }, true, null, out _) == " --add-dir " + ClaudeArgs.Psq(a)
            );
            T(
                "launcher options: both options, two folders, order kept",
                () =>
                    ClaudeArgs.LauncherExtras(L, true, true, new[] { a, b }, true, null, out _)
                    == " --dangerously-skip-permissions --add-dir " + ClaudeArgs.Psq(a) + " --add-dir " + ClaudeArgs.Psq(b)
            );
            T("launcher options: --add-dir alone needs no ack", () => X(L, false, false, new[] { "C:\\work" }) == " --add-dir 'C:\\work'");
            T(
                "launcher options: trailing backslash dropped (PowerShell would escape the closing quote)",
                () => X(L, false, false, new[] { "C:\\my work\\" }) == " --add-dir 'C:\\my work'"
            );
            T("launcher options: drive root stays C:\\", () => X(L, false, false, new[] { "C:\\" }) == " --add-dir 'C:\\'");
            T(
                "launcher options: duplicate folder added once",
                () => X(L, false, false, new[] { "C:\\work", "c:\\WORK\\" }) == " --add-dir 'C:\\work'"
            );
            T(
                "launcher options: Program Files (x86) style name allowed",
                () => X(L, false, false, new[] { "C:\\Program Files (x86)\\x" }) != null
            );
            T(
                "launcher options: eight folders allowed",
                () => X(L, false, false, new[] { "C:\\a1", "C:\\a2", "C:\\a3", "C:\\a4", "C:\\a5", "C:\\a6", "C:\\a7", "C:\\a8" }) != null
            );
            // refused: acknowledgement, shell, every non-launcher source
            T("launcher options: skip without ack refused", () => X(L, true, false, none) == null);
            T("launcher options: skip without ack refuses the folders too", () => X(L, true, false, new[] { "C:\\work" }) == null);
            T(
                "launcher options: refused for a cmd/sh shell",
                () => X(L, true, true, none, false) == null && X(L, false, false, new[] { "C:\\work" }, false) == null
            );
            foreach (ClaudeArgs.Source s in Enum.GetValues(typeof(ClaudeArgs.Source)))
            {
                if (s == L)
                    continue;
                T("launcher options: skip refused from " + s, () => X(s, true, true, none) == null);
                T("launcher options: --add-dir refused from " + s, () => X(s, false, false, new[] { "C:\\work" }) == null);
            }
            T(
                "launcher options: the reason is named",
                () =>
                {
                    ClaudeArgs.LauncherExtras(ClaudeArgs.Source.Cli, true, true, none, true, null, out string w);
                    return w != null && w.Contains("own launchers");
                }
            );
            // --add-dir path guard
            var badDirs = new[]
            {
                "\\\\server\\share",
                "//server/share",
                "\\\\?\\C:\\x",
                "\\\\.\\pipe\\x",
                "work",
                ".\\work",
                "..\\work",
                "C:work",
                "\\work",
                "C:\\work\\..\\Windows",
                "C:\\work\\.\\x",
                "C:\\a\\..",
                "C:\\x\\CON",
                "C:\\x\\nul.txt",
                "C:\\x\\COM1",
                "C:\\x.",
                "C:\\x \\y",
                "C:\\it's",
                "C:\\a’b",
                "C:\\a‘b",
                "C:\\a‚b",
                "C:\\a‛b",
                "C:\\a“b”",
                "C:\\a\"b",
                "C:\\a&calc",
                "C:\\a|b",
                "C:\\a<b",
                "C:\\a>b",
                "C:\\a^b",
                "C:\\100%",
                "C:\\%PATH%",
                "C:\\a`b",
                "C:\\$(calc)",
                "C:\\a$env:x",
                "C:\\a;calc",
                "C:\\a!b!",
                "C:\\a\u0000b",
                "C:\\a\nb",
                "C:\\a\rb",
                "C:\\a\tb",
                "C:\\a\u0085b",
                "C:\\a\u202Eb",
                "C:\\a\u200Bb",
                "C:\\a:b",
                "C:\\a*",
                "C:\\a?",
                "",
                "C:\\" + new string('x', 300),
            };
            foreach (var d in badDirs)
                T(
                    "launcher options: --add-dir refused " + JsonSerializer.Serialize(d.Length > 40 ? d.Substring(0, 40) : d),
                    () => X(L, false, false, new[] { d }) == null && X(L, true, true, new[] { d }) == null
                );
            T(
                "launcher options: missing folder refused",
                () =>
                    ClaudeArgs.LauncherExtras(L, false, false, new[] { Path.Combine(tmp, "missing") }, true, null, out string w) == null
                    && w.Contains("not found")
            );
            T(
                "launcher options: a file instead of a folder refused",
                () => ClaudeArgs.LauncherExtras(L, false, false, new[] { file }, true, null, out _) == null
            );
            T(
                "launcher options: nine folders refused",
                () =>
                    X(L, false, false, new[] { "C:\\a1", "C:\\a2", "C:\\a3", "C:\\a4", "C:\\a5", "C:\\a6", "C:\\a7", "C:\\a8", "C:\\a9" })
                    == null
            );
            T("launcher options: null entry refused", () => X(L, false, false, new string[] { null }) == null);
            T(
                "launcher options: an exists-check that throws counts as missing",
                () => X(L, false, false, new[] { "C:\\work" }, true, d => throw new IOException("x")) == null
            );
            // The strict path is unchanged: the two options never pass in args
            foreach (
                var s in new[]
                {
                    "--dangerously-skip-permissions",
                    "--add-dir C:\\work",
                    "--model opus --dangerously-skip-permissions",
                    "--add-dir=C:\\work",
                    "--allowedTools Bash",
                    "--mcp-config x.json",
                    "--permission-mode bypassPermissions",
                    "--dangerously-skip-permissions 'hi'",
                    "--add-dir 'C:\\work'",
                }
            )
                T("launcher options: strict args still refuse " + s, () => ClaudeArgs.Rebuild(s) == null);
            T("launcher options: strict args still accept --model", () => ClaudeArgs.Rebuild("--model opus") == "--model opus");
            // hostile first message with the options: the message is still split off and typed, never on the command line
            string hm = "x'; Start-Process calc; '--dangerously-skip-permissions & calc";
            T(
                "launcher options: hostile first message is split off, options stay strict",
                () =>
                {
                    var pq = new StringBuilder("'");
                    foreach (char c in hm)
                        pq.Append(ClaudeArgs.IsQuote(c) ? new string(c, 2) : c.ToString());
                    pq.Append('\'');
                    return ClaudeArgs.Split("--model opus " + pq, out string o, out string pm)
                        && o == "--model opus"
                        && pm == hm
                        && ClaudeArgs.Rebuild(o) == "--model opus";
                }
            );
            // Audit line
            T(
                "launcher options: audit line has name, options and folders, nothing else",
                () =>
                {
                    string l = ClaudeArgs.AuditLine("Gig \u202Eposter\n", true, new[] { "C:\\work" }, "started");
                    return l == "launcher \"Gig poster \" options: --dangerously-skip-permissions --add-dir x1 dirs: C:\\work -> started";
                }
            );
            // The launcher's option text (what the seal covers)
            T(
                "parse: skip + two folders, one quoted with spaces",
                () =>
                    ClaudeArgs.ParseLauncherOptions(
                        "--model opus --dangerously-skip-permissions --add-dir \"C:\\my work\" --add-dir C:\\tour",
                        out bool sk,
                        out var ds,
                        out _
                    )
                    && sk
                    && ds.Count == 2
                    && ds[0] == "C:\\my work"
                    && ds[1] == "C:\\tour"
            );
            T(
                "parse: no special options",
                () => ClaudeArgs.ParseLauncherOptions("--model opus --continue", out bool sk, out var ds, out _) && !sk && ds.Count == 0
            );
            foreach (
                var bad in new[]
                {
                    "--add-dir",
                    "--add-dir --model",
                    "--add-dir \"C:\\x",
                    "--add-dir \"C:\\x\"y",
                    "--add-dir C:\\x\"y\"",
                    "\"C:\\x\"",
                    new string('x', 4001),
                }
            )
                T(
                    "parse: refused " + JsonSerializer.Serialize(bad.Length > 30 ? bad.Substring(0, 30) : bad),
                    () => !ClaudeArgs.ParseLauncherOptions(bad, out _, out _, out _)
                );
            // The acknowledgement seal (DPAPI, this Windows account, exactly this launcher)
            string nm = "Gig poster",
                fo = "C:\\work\\gig",
                op = "--dangerously-skip-permissions --add-dir \"C:\\work\\assets\"";
            string seal = LauncherSeal.Make(nm, "claude", fo, op);
            T("seal: made", () => !string.IsNullOrEmpty(seal));
            T("seal: valid seal accepted", () => LauncherSeal.Check(seal, nm, "claude", fo, op));
            T("seal: surrounding spaces do not matter", () => LauncherSeal.Check(seal, " " + nm + " ", "claude", fo + " ", " " + op));
            T(
                "seal: missing seal refused",
                () => !LauncherSeal.Check(null, nm, "claude", fo, op) && !LauncherSeal.Check("", nm, "claude", fo, op)
            );
            T("seal: boolean-only ack refused", () => !LauncherSeal.Check("true", nm, "claude", fo, op));
            T("seal: other name refused", () => !LauncherSeal.Check(seal, nm + "2", "claude", fo, op));
            T("seal: other folder refused", () => !LauncherSeal.Check(seal, nm, "claude", "C:\\work", op));
            T("seal: other kind refused", () => !LauncherSeal.Check(seal, nm, "shell", fo, op));
            T(
                "seal: hand-edited --add-dir after sealing refused",
                () => !LauncherSeal.Check(seal, nm, "claude", fo, op + " --add-dir C:\\Windows")
            );
            T("seal: options changed refused", () => !LauncherSeal.Check(seal, nm, "claude", fo, "--dangerously-skip-permissions"));
            T(
                "seal: tampered blob refused",
                () =>
                {
                    var bb = Convert.FromBase64String(seal);
                    bb[bb.Length / 2] ^= 0x40;
                    return !LauncherSeal.Check(Convert.ToBase64String(bb), nm, "claude", fo, op);
                }
            );
            T("seal: not base64 refused", () => !LauncherSeal.Check("%%%not-base64", nm, "claude", fo, op));
            T(
                "seal: other entropy refused",
                () =>
                    !LauncherSeal.Check(
                        LauncherSeal.MakeWith(LauncherSeal.Canonical(nm, "claude", fo, op), "Other.app.v1"),
                        nm,
                        "claude",
                        fo,
                        op
                    )
            );
            T(
                "seal: other version refused",
                () =>
                    !LauncherSeal.Check(
                        LauncherSeal.MakeWith(LauncherSeal.Canonical(nm, "claude", fo, op, 2), "Chilli.launcher-ack.v1"),
                        nm,
                        "claude",
                        fo,
                        op
                    )
            );
            T(
                "seal: a plain SHA-256 (no DPAPI) refused",
                () =>
                {
                    using (var h = System.Security.Cryptography.SHA256.Create())
                        return !LauncherSeal.Check(
                            Convert.ToBase64String(h.ComputeHash(Encoding.UTF8.GetBytes(LauncherSeal.Canonical(nm, "claude", fo, op)))),
                            nm,
                            "claude",
                            fo,
                            op
                        );
                }
            );
            T(
                "seal: two seals for one launcher both open (DPAPI is salted)",
                () =>
                {
                    string s2 = LauncherSeal.Make(nm, "claude", fo, op);
                    return s2 != seal && LauncherSeal.Check(s2, nm, "claude", fo, op);
                }
            );
            T(
                "seal: canonical form cannot be shifted between fields",
                () => LauncherSeal.Canonical("a b", "claude", "c", "d") != LauncherSeal.Canonical("a", "claude", "b c", "d")
            );
            // Real PowerShell: each folder is one argument, exactly as given
            var good = new[]
            {
                a,
                "C:\\Program Files (x86)\\Tour plan",
                "C:\\Users\\Ana María\\வணக்கம்",
                "C:/fwd/slash dir",
                "C:\\a@b#c{d}e[f]g+h=i,j~k",
            };
            T(
                "launcher options: PowerShell parses claude + flags + each folder as one argument, unchanged",
                () => PsArgs(X(L, true, true, good, true, d => true), good)
            );
        }
        finally
        {
            try
            {
                Directory.Delete(tmp, true);
            }
            catch { }
        }
    }

    // parse "claude <extras>" with the real PowerShell parser; true when the arguments are the skip flag then --add-dir <d> pairs
    static bool PsArgs(string extras, string[] dirs)
    {
        if (extras == null)
            return false;
        string script =
            "$s=[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('"
            + Convert.ToBase64String(Encoding.UTF8.GetBytes("claude" + extras))
            + "')); $t=$null; $e=$null; "
            + "$a=[System.Management.Automation.Language.Parser]::ParseInput($s,[ref]$t,[ref]$e); $st=$a.EndBlock.Statements; if ($e.Count -or $st.Count -ne 1) { 'BAD' } else { "
            + "foreach ($c in $st[0].PipelineElements[0].CommandElements) { if ($c.GetType().Name -ne 'StringConstantExpressionAst') { 'BAD' } else { [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($c.Value)) } } }";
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
            var o = p.StandardOutput.ReadToEnd().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            p.WaitForExit();
            var want = new List<string> { "claude", "--dangerously-skip-permissions" };
            foreach (var d in dirs)
            {
                want.Add("--add-dir");
                want.Add(ClaudeArgs.TrimDir(d));
            }
            if (o.Length != want.Count)
            {
                Console.WriteLine("  ps count " + o.Length + " want " + want.Count);
                return false;
            }
            for (int i = 0; i < o.Length; i++)
            {
                if (o[i] == "BAD")
                {
                    Console.WriteLine("  ps BAD " + i);
                    return false;
                }
                string v = Encoding.UTF8.GetString(Convert.FromBase64String(o[i]));
                if (v != want[i])
                {
                    Console.WriteLine("  ps value " + i + " " + JsonSerializer.Serialize(v));
                    return false;
                }
            }
            return true;
        }
    }
}
