using System;
using System.IO;

// The command line of Chilli.exe, above all --split (app\LaunchArgs.cs).
static class LaunchArgsTests
{
    public static void Run(Action<string, Func<bool>> T)
    {
        Req P(params string[] a) => LaunchArgs.Parse(a);
        T(
            "split: right",
            () =>
            {
                var r = P("--claude", "--split", "right");
                return r.claude && r.split == "right" && !r.splitBad;
            }
        );
        T(
            "split: down",
            () =>
            {
                var r = P("--split", "down", "--cwd", "C:\\work");
                return r.split == "down" && r.cwd == "C:\\work" && !r.splitBad;
            }
        );
        T(
            "split: case-insensitive, stored lowercase",
            () => P("--split", "RIGHT").split == "right" && P("--split", "Down").split == "down"
        );
        T(
            "split: unknown value refused (no split, flagged)",
            () =>
            {
                var r = P("--claude", "--split", "left");
                return r.split == null && r.splitBad && r.claude;
            }
        );
        T("split: unknown value is not opened as a file", () => P("--split", "notes.md").files.Count == 0);
        T(
            "split: missing value at the end",
            () =>
            {
                var r = P("--claude", "--split");
                return r.split == null && r.splitBad;
            }
        );
        T(
            "split: missing value before another option keeps that option",
            () =>
            {
                var r = P("--split", "--claude", "--name", "x");
                return r.claude && r.name == "x" && r.split == null && r.splitBad;
            }
        );
        T(
            "split: repeated with the same value",
            () =>
            {
                var r = P("--split", "right", "--split", "right");
                return r.split == "right" && !r.splitBad;
            }
        );
        T(
            "split: repeated with different values refused",
            () =>
            {
                var r = P("--split", "right", "--split", "down");
                return r.split == null && r.splitBad;
            }
        );
        T(
            "split: a bad value is not rescued by a later good one",
            () =>
            {
                var r = P("--split", "x", "--split", "down");
                return r.split == null && r.splitBad;
            }
        );
        T(
            "split: absent -> nothing",
            () =>
            {
                var r = P("--claude");
                return r.split == null && !r.splitBad;
            }
        );
        foreach (
            var v in new[] { "right\"", "right;calc", "right & calc", "down\n", " right", "right ", "rig\u0127t", "'right'", "$(calc)", "" }
        )
            T(
                "split: hostile value refused: " + v.Replace("\n", "\\n"),
                () =>
                {
                    var r = P("--split", v);
                    return r.split == null && LaunchArgs.SplitValue(v) == null;
                }
            );
        T(
            "split: --prompt value that looks like --split is the prompt",
            () =>
            {
                var r = P("--claude", "--prompt", "--split down", "--split", "right");
                return r.prompt == "--split down" && r.split == "right";
            }
        );
        T(
            "split: --prompt --split takes --split as the prompt text (refused later)",
            () =>
            {
                var r = P("--claude", "--prompt", "--split", "down");
                return r.prompt == "--split" && r.split == null && r.files.Count == 1;
            }
        );
        T(
            "split: hostile prompt characters stay in the prompt only",
            () =>
            {
                string pr = "x' ; calc ; '\" & | < > ^ % `$(rm)` \u2019";
                var r = P("--claude", "--prompt", pr, "--split", "down", "--name", "n\"a");
                return r.prompt == pr && r.split == "down" && r.name == "n\"a" && ClaudeArgs.PromptProblem(pr) != null;
            }
        );
        T(
            "split: other options unchanged by the move (--action, --shot, files)",
            () =>
            {
                var r = P("--action", "newTab", "--shot", "x.png", "a.md");
                return r.action == "newTab" && r.shot == "x.png" && r.raise && r.files.Count == 1 && r.files[0] == Path.GetFullPath("a.md");
            }
        );
        T("split: SplitValue null-safe", () => LaunchArgs.SplitValue(null) == null);
    }
}
