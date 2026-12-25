using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;

// A session keeps the PATH it was started with, but an update removes old versions. So sessions get this small program, whose
// place never changes: it starts the chilli-cli of the version in use, with the same words, and gives its exit code back.
// It lies in Programs\Chilli\cli, and in the bin folder of a version that an update removed (tools\setup\Setup.cs).
static class CliStart
{
    const int NotFound = 1;

    static int Main()
    {
        string here = Assembly.GetExecutingAssembly().Location,
            exe = Find(Path.GetDirectoryName(here));
        if (exe == null || exe.Equals(here, StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("chilli-cli: the program files of Chilli are missing. Run its Setup file again.");
            return NotFound;
        }
        // the rest of the command line exactly as it was typed (no re-quoting)
        string rest = Regex.Match(Environment.CommandLine, "^\\s*(?:\"[^\"]*\"|\\S+)\\s?(.*)$", RegexOptions.Singleline).Groups[1].Value;
        Console.CancelKeyPress += (s, e) => e.Cancel = true; // Ctrl+C is for the program that does the work
        using (var p = Process.Start(new ProcessStartInfo(exe, rest) { UseShellExecute = false }))
        {
            p.WaitForExit();
            return p.ExitCode;
        }
    }

    static string Find(string dir)
    {
        // the program folder is one up from cli, or three up from versions\<name>\bin; nowhere else
        var d = new DirectoryInfo(dir);
        for (int up = 0; d != null && up <= 3; up++, d = d.Parent)
        {
            if (up != 1 && up != 3)
                continue;
            string file = Path.Combine(d.FullName, "current.txt");
            if (!File.Exists(file))
                continue;
            string name = File.ReadAllText(file).Trim();
            // a folder name below versions\, never a path
            if (!Regex.IsMatch(name, @"^[0-9][A-Za-z0-9.-]{0,40}$") || name.EndsWith(".", StringComparison.Ordinal))
                return null;
            string exe = Path.Combine(d.FullName, "versions", name, "bin", "chilli-cli.exe");
            return File.Exists(exe) ? exe : null;
        }
        return null;
    }
}
