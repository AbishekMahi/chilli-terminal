using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

// Sign-ins from 1Password, through its own program "op", which asks the user with Touch ID, Windows Hello or a password.
// Only a click of the user starts it (app/PreviewFill.cs). A password goes from here into the page and nowhere else.
static class OnePassword
{
    public const int MaxEntries = 8;
    const int AskMs = 90000, // the user may have to unlock it
        MaxOut = 8 * 1024 * 1024;

    public sealed class Entry
    {
        public string Id,
            Title,
            User;
    }

    public static bool Installed => ProgPath.Find("op") != null;

    // Null = it did not answer: it is locked, or its settings do not allow the program.
    public static List<Entry> For(string host)
    {
        string json = Run("item", "list", "--categories", "Login", "--format", "json");
        return json == null ? null : Fitting(json, host);
    }

    public static (string User, string Password)? Get(string id)
    {
        string json = Run("item", "get", id, "--format", "json", "--reveal");
        return json == null ? null : Fields(json);
    }

    // An entry fits its own website and the ones below it: example.com also login.example.com, but never the other way round.
    public static bool Fits(string saved, string host)
    {
        if (!saved.Contains("://"))
            saved = "https://" + saved;
        if (!Uri.TryCreate(saved, UriKind.Absolute, out var u) || u.IdnHost.Length == 0)
            return false;
        string of = u.IdnHost.ToLowerInvariant();
        host = host.ToLowerInvariant();
        if (of == host)
            return true;
        if (of.StartsWith("www.", StringComparison.Ordinal))
            of = of.Substring(4);
        return of == host || of.Contains('.') && u.HostNameType == UriHostNameType.Dns && host.EndsWith("." + of, StringComparison.Ordinal);
    }

    public static List<Entry> Fitting(string json, string host)
    {
        var all = new List<Entry>();
        using (var d = JsonDocument.Parse(json))
            if (d.RootElement.ValueKind == JsonValueKind.Array)
                foreach (var x in d.RootElement.EnumerateArray())
                    if (all.Count < MaxEntries && x.TryGetProperty("urls", out var urls) && urls.ValueKind == JsonValueKind.Array)
                        foreach (var u in urls.EnumerateArray())
                            if (Fits(S(u, "href"), host) && IsId(S(x, "id")))
                            {
                                all.Add(
                                    new Entry
                                    {
                                        Id = S(x, "id"),
                                        Title = TextClean.Clean(S(x, "title"), 60).Trim(),
                                        User = TextClean.Clean(S(x, "additional_information"), 60).Trim(),
                                    }
                                );
                                break;
                            }
        return all;
    }

    public static (string User, string Password)? Fields(string json)
    {
        string user = "",
            password = "";
        using (var d = JsonDocument.Parse(json))
            if (d.RootElement.TryGetProperty("fields", out var fields) && fields.ValueKind == JsonValueKind.Array)
                foreach (var x in fields.EnumerateArray())
                    if (S(x, "purpose") == "USERNAME")
                        user = S(x, "value");
                    else if (S(x, "purpose") == "PASSWORD")
                        password = S(x, "value");
        return user.Length + password.Length == 0 ? null : (user, password);
    }

    static bool IsId(string s)
    {
        if (s.Length == 0 || s.Length > 64)
            return false;
        foreach (char c in s)
            if (!char.IsAsciiLetterOrDigit(c))
                return false;
        return true;
    }

    static string S(JsonElement e, string k)
    {
        return e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
    }

    static string Run(params string[] args)
    {
        string op = ProgPath.Find("op");
        if (op == null)
            return null;
        var info = new ProcessStartInfo(op)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = Os.Neutral,
        };
        foreach (string a in args)
            info.ArgumentList.Add(a);
        try
        {
            using (var p = Process.Start(info))
            {
                p.StandardInput.Close(); // it must not wait for words that nobody can type
                var errors = p.StandardError.BaseStream.CopyToAsync(System.IO.Stream.Null);
                var text = Task.Run(() =>
                {
                    var b = new StringBuilder();
                    var part = new char[16384];
                    for (int n; (n = p.StandardOutput.Read(part, 0, part.Length)) > 0 && b.Length <= MaxOut; )
                        b.Append(part, 0, n);
                    return b.ToString();
                });
                if (!text.Wait(AskMs) || text.Result.Length > MaxOut || !p.WaitForExit(2000))
                {
                    p.Kill(true);
                    return null;
                }
                return p.ExitCode == 0 ? text.Result : null;
            }
        }
        catch (Exception)
        {
            return null;
        }
    }
}
