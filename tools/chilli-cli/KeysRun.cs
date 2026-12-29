using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

// chilli-cli keys: reads the arguments and finds the program to start, without starting or asking anything.
static class KeysRun
{
    // app/VaultServices.cs has them; a test compares
    public const string Known =
        "GITHUB_TOKEN GITLAB_TOKEN STRIPE_SECRET_KEY SENTRY_AUTH_TOKEN VERCEL_TOKEN NETLIFY_AUTH_TOKEN RENDER_API_KEY\n"
        + "  CLOUDFLARE_API_TOKEN DIGITALOCEAN_TOKEN HETZNER_TOKEN SUPABASE_ACCESS_TOKEN OPENAI_API_KEY OPENROUTER_API_KEY\n"
        + "  GROQ_API_KEY MISTRAL_API_KEY ELEVENLABS_API_KEY HUGGINGFACE_TOKEN FIGMA_TOKEN AIRTABLE_TOKEN HUBSPOT_TOKEN\n"
        + "  SENDGRID_API_KEY BREVO_API_KEY POSTHOG_KEY";
    public const string Usage =
        @"chilli-cli keys - use API keys that the owner saved in Chilli, without seeing them (Settings > API keys)

  chilli-cli keys list [--json]                    names, services and addresses; never a value
  chilli-cli keys call NAME METHOD PATH [BODY] [--json]
                     Chilli sends the request to the address saved with the key and prints the answer.
                     PATH starts with / and comes after that address. BODY is JSON; - reads it from the input
  chilli-cli keys run NAME[,NAME2] -- PROGRAM [ARGUMENTS]
                     starts one program with the keys as environment variables and hides them in what it prints
  chilli-cli keys setup NAME [--url ADDRESS] [--header NAME | --login] [--run] [--test PATH] [--note TEXT] [--also NAME2 ...]
                     opens a box in the window, filled in, where the owner only pastes the key. You never get it.
                     Chilli saves and tests it, and this command tells you when it is there
                     --url     the start of the service's API. Not needed for the known services below
                     --header  for a service that does not take ""Authorization: Bearer"", for example X-Api-Key
                     --login   for a service with user name and password
                     --run     commands may use the key (keys run); without --url this is needed
                     --test    a path that only reads and needs the key, for example /me. Known services have one
                     --note    where the owner creates the key, in a few words
                     --also    one more key in the same box, with options of its own, up to 5 keys
  chilli-cli keys replace NAME [--note TEXT]
                     the same box for a key that is old or refused; its address stays

Known services: with exactly these names the address, the header and the test are filled in, so no option is needed.
  " + Known + @"
For your own server these need only --url: COOLIFY_TOKEN, UMAMI_API_KEY, GRAFANA_TOKEN, N8N_API_KEY, JIRA_API_TOKEN.

Before keys setup: the owner often does not know the address, so find out everything except the key yourself.
  - Look up in the documentation of the service: the API address, how it takes a key, where the key is created.
  - For the owner's own server look in the project first: .env files (names and addresses only), docker-compose, the script tag
    of a website, the README, or the domains of the apps in Coolify (keys call). Ask the owner only if nothing is found.
  - Check the address without a key: the --test path should answer 401 or 403, not 404 or a web page.

The owner allows each key in the Chilli window: once, always for reading, or always for everything the key may do. What is always
allowed does not ask and does not count as a question. The owner can also turn all questions off in Settings > API keys, for
example for work at night. For a task with many requests tell the owner before the first one, so that
they can choose it.
A question waits up to 100 seconds. Works only inside a Chilli session, also in the background, as long as the shell that
started the command waits for it.

Examples:
  chilli-cli keys call COOLIFY_TOKEN GET /api/v1/applications
  chilli-cli keys call POSTHOG_KEY GET /api/projects/
  chilli-cli keys run STRIPE_TEST_KEY -- npm test
  chilli-cli keys setup UMAMI_API_KEY --url https://umami.example.com/api
  chilli-cli keys setup GITHUB_TOKEN --also SHOP_KEY --url https://api.example.com --header X-Api-Key --test /me";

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
            case "replace":
                q["what"] = "setup";
                q["items"] = Setup(a, a[0] == "replace");
                return q;
            default:
                throw new ArgumentException("keys needs list, call, run, setup or replace (chilli-cli keys help)");
        }
    }

    static List<Dictionary<string, object>> Setup(List<string> a, bool replace)
    {
        var items = new List<Dictionary<string, object>>();
        for (int i = 0; i < a.Count; i++)
        {
            string option = a[i];
            // the first word is the command itself: a name follows it, as after --also
            if (i == 0 || option == "--also" && !replace)
            {
                if (++i >= a.Count || a[i].StartsWith('-'))
                    throw new ArgumentException(a[0] + " needs a NAME, for example UMAMI_API_KEY");
                items.Add(new Dictionary<string, object> { ["name"] = a[i] });
                if (replace)
                    items[^1]["replace"] = true;
            }
            else if (!replace && (option == "--run" || option == "--login"))
                items[^1][option.Substring(2)] = true;
            else if (option == "--note" || !replace && (option == "--url" || option == "--header" || option == "--test"))
            {
                if (++i >= a.Count)
                    throw new ArgumentException(option + " needs a value");
                items[^1][option.Substring(2)] = a[i];
            }
            else
                throw new ArgumentException(
                    replace ? "replace takes a NAME and --note; the address stays" : "setup takes --url, --header, --login, --run, --test, --note and --also. The owner pastes the key in the window"
                );
        }
        return items;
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
