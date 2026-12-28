using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

// chilli-cli keys: reads the arguments and finds the program to start, without starting or asking anything.
static class KeysRun
{
    public const string Usage =
        @"chilli-cli keys - use API keys that the owner saved in Chilli, without seeing them (Settings > API keys)

  chilli-cli keys list [--json]                    names, services and addresses; never a value
  chilli-cli keys call NAME METHOD PATH [BODY] [--json]
                     Chilli sends the request to the address saved with the key and prints the answer.
                     PATH starts with / and comes after that address. BODY is JSON; - reads it from the input
  chilli-cli keys run NAME[,NAME2] -- PROGRAM [ARGUMENTS]
                     starts one program with the keys as environment variables and hides them in what it prints
  chilli-cli keys setup NAME --url ADDRESS [--header NAME] [--run] [--note TEXT]
                     prepares a new key: the owner sees it, opens the settings and pastes the key there. You never get it.
                     ADDRESS is the start of the service's API; NAME, for example UMAMI_API_KEY
                     --header  for a service that does not take ""Authorization: Bearer"", for example X-Api-Key
                     --run     commands may use the key (keys run); without --url this is needed
                     --note    where the owner finds or creates the key, in a few words

When a service has no key yet: look up its API address and how it takes a key, run keys setup, then wait until the owner says
that the key is saved. If you do not know the address of their own server, ask them first.

The owner allows each key once or for the project in the Chilli window; a request that changes something is asked every time.
A question waits up to 100 seconds. Works only inside a Chilli session.

Examples:
  chilli-cli keys call COOLIFY_TOKEN GET /api/v1/applications
  chilli-cli keys call POSTHOG_KEY GET /api/projects/
  chilli-cli keys run STRIPE_TEST_KEY -- npm test
  chilli-cli keys setup UMAMI_API_KEY --url https://umami.example.com/api --note ""Umami > Settings > API keys > Create key""";

    // null = show the help; ArgumentException = wrong use. program: what "run" starts
    public static Dictionary<string, object> Parse(List<string> a, Func<string> input, out List<string> program)
    {
        program = null;
        if (a.Count == 0 || a[0] == "help" || a[0] == "--help" || a[0] == "-h")
            return null;
        var q = new Dictionary<string, object> { ["op"] = "keys", ["what"] = a[0] };
        switch (a[0])
        {
            case "list":
                if (a.Count > 1)
                    throw new ArgumentException("unexpected argument: " + a[1]);
                return q;
            case "call":
                if (a.Count < 4 || a.Count > 5)
                    throw new ArgumentException("call needs NAME METHOD PATH and maybe one BODY (quote it)");
                q["name"] = a[1];
                q["method"] = a[2];
                // Git Bash turns a path that starts with / into one of Windows
                if (!a[3].StartsWith('/'))
                    throw new ArgumentException("PATH starts with / (in Git Bash write two: //api/v1)");
                q["path"] = a[3].StartsWith("//", StringComparison.Ordinal) ? a[3].Substring(1) : a[3];
                if (a.Count == 5)
                    q["body"] = a[4] == "-" ? input() : a[4];
                return q;
            case "run":
                int at = a.IndexOf("--");
                if (at != 2 || a.Count < 4)
                    throw new ArgumentException("run needs NAME -- PROGRAM (several names with a comma and no space)");
                program = a.Skip(3).ToList();
                q["names"] = a[1].Split(',', StringSplitOptions.RemoveEmptyEntries);
                q["command"] = program;
                return q;
            case "setup":
                return Setup(a, q);
            default:
                throw new ArgumentException("keys needs list, call, run or setup (chilli-cli keys help)");
        }
    }

    static Dictionary<string, object> Setup(List<string> a, Dictionary<string, object> q)
    {
        if (a.Count < 2 || a[1].StartsWith('-'))
            throw new ArgumentException("setup needs a NAME, for example UMAMI_API_KEY");
        q["name"] = a[1];
        for (int i = 2; i < a.Count; i++)
        {
            string option = a[i];
            if (option == "--run")
            {
                q["run"] = true;
                continue;
            }
            if (option != "--url" && option != "--header" && option != "--note")
                throw new ArgumentException("setup takes --url, --header, --run and --note. The owner pastes the key in the window");
            if (++i >= a.Count)
                throw new ArgumentException(option + " needs a value");
            q[option.Substring(2)] = a[i];
        }
        return q;
    }

    // The full path of a program: as given with a folder, else from PATH. Never from the current folder by itself. null = not found
    public static string Find(string name, string path, string endings, bool windows)
    {
        bool folder = name.Contains('/') || windows && (name.Contains('\\') || name.Contains(':'));
        var ends = new List<string> { "" };
        if (windows)
        {
            var known = (string.IsNullOrEmpty(endings) ? ".COM;.EXE;.BAT;.CMD" : endings).Split(';', StringSplitOptions.RemoveEmptyEntries);
            // a file without a known ending is no program there: npm beside npm.cmd is a script for another shell
            if (!known.Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase)))
                ends.Clear();
            ends.AddRange(known);
        }
        var folders = folder ? new[] { "" } : (path ?? "").Split(windows ? ';' : ':').Select(d => d.Trim().Trim('"')).Where(Path.IsPathFullyQualified);
        foreach (string dir in folders)
        foreach (string end in ends)
            try
            {
                string file = Path.GetFullPath(dir.Length == 0 ? name + end : Path.Combine(dir, name + end));
                if (File.Exists(file))
                    return file;
            }
            catch (ArgumentException) { }
        return null;
    }

    // Windows runs these files with cmd.exe, which gives such characters a meaning of their own
    public static bool BatchTrouble(string file, IEnumerable<string> arguments)
    {
        return (file.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".bat", StringComparison.OrdinalIgnoreCase))
            && arguments.Any(a => a.IndexOfAny("\"%&|<>^!\r\n".ToCharArray()) >= 0);
    }

    // text of a service for a terminal: no character that controls it
    public static string Plain(string text)
    {
        return string.Concat((text ?? "").Select(c => c == '\n' || c == '\t' || !char.IsControl(c) ? c.ToString() : c == '\r' ? "" : "?"));
    }
}
