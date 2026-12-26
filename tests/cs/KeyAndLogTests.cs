using System;
using System.IO;
using System.Linq;

// app/SessionKeys.cs and app/CrashLog.cs
static class KeyAndLogTests
{
    public static void Run(Action<string, Func<bool>> T)
    {
        string dir = Path.Combine(Path.GetTempPath(), "chilli-keys-" + Environment.ProcessId);
        string home = Path.Combine(dir, "keys-test"),
            table = Path.Combine(home, "session-keys.json");
        T(
            "session key: finds its session, also after a restart of the window",
            () =>
            {
                var k = new SessionKeys(home);
                string a = k.New(3),
                    b = k.New(4);
                var again = new SessionKeys(home);
                return a != b && k.Of(a) == 3 && k.Of(b) == 4 && again.Of(a) == 3 && again.Has(4) && !again.Has(5);
            }
        );
        T(
            "session key: a wrong, short or missing one is nobody's",
            () =>
            {
                var k = new SessionKeys(home);
                string a = k.New(3);
                return k.Of(null) == 0
                    && k.Of("") == 0
                    && k.Of("3") == 0
                    && k.Of(a.Substring(1)) == 0
                    && k.Of((a[0] == '0' ? "1" : "0") + a.Substring(1)) == 0;
            }
        );
        T(
            "session key: a new one and a closed session end the old one",
            () =>
            {
                var k = new SessionKeys(home);
                string a = k.New(3),
                    b = k.New(3);
                bool ok = k.Of(a) == 0 && k.Of(b) == 3;
                k.Forget(3);
                return ok && k.Of(b) == 0 && !k.Has(3) && !new SessionKeys(home).Has(3);
            }
        );
        T(
            "session key: the table does not hold the key itself",
            () =>
            {
                string a = new SessionKeys(home).New(6);
                return !File.ReadAllText(table).Contains(a);
            }
        );
        T(
            "session key: a damaged table asks every session for a key",
            () =>
            {
                string d = Path.Combine(home, "bad");
                Directory.CreateDirectory(d);
                File.WriteAllText(Path.Combine(d, "session-keys.json"), "{\"1\":");
                new SessionKeys(d).New(5); // writes the table again
                return new SessionKeys(d).Has(99);
            }
        );
        string logs = Path.Combine(dir, "log-test"),
            file = Path.Combine(logs, "errors.log");
        void Fresh()
        {
            if (Directory.Exists(logs))
                Directory.Delete(logs, true);
            CrashLog.Reset(logs);
        }
        T(
            "error log: the kind and the place, never the message or a path",
            () =>
            {
                Fresh();
                try
                {
                    throw new IOException("secret text", new InvalidOperationException("inner secret"));
                }
                catch (Exception e)
                {
                    CrashLog.Write("window", e);
                }
                string s = File.ReadAllText(file);
                return s.Contains("window: IOException") && s.Contains("< InvalidOperationException") && !s.Contains("secret");
            }
        );
        T(
            "error log: a thrown error names its method, not the file it was built from",
            () =>
            {
                string s = "";
                try
                {
                    int.Parse("x");
                }
                catch (Exception e)
                {
                    s = CrashLog.Describe(e);
                }
                return s.Contains("KeyAndLogTests") && !s.Contains(".cs") && !s.Contains(":line");
            }
        );
        T(
            "error log: of a page error only the kind and Chilli's own places stay",
            () =>
            {
                Fresh();
                CrashLog.Page(
                    "TypeError",
                    "TypeError: at C:\\secret.js:3:4\n at x https://term.local/ secret.js:5:6 here\n    at f (https://term.local/preview.js:12:34)\n    at https://term.local/app.js:1:2"
                );
                CrashLog.Page("my secret", "/home/secret/x");
                string s = File.ReadAllText(file);
                return s.Contains("page: TypeError\n  preview.js:12:34 app.js:1:2\n")
                    && s.Contains("page: Error\n")
                    && !s.Contains("secret");
            }
        );
        T(
            "error log: the same error again and floods are left out",
            () =>
            {
                Fresh();
                for (int i = 0; i < 5; i++)
                    CrashLog.Note("same");
                bool once = File.ReadAllLines(file).Length <= 2; // two when the minute changes in between
                for (int i = 0; i < 200; i++)
                    CrashLog.Note("other " + i);
                return once && File.ReadAllLines(file).Length < 50;
            }
        );
        T(
            "error log: a window that did not end is noticed by the next one, a closed one is not",
            () =>
            {
                Fresh();
                CrashLog.WindowStarted();
                CrashLog.WindowEnded();
                CrashLog.WindowStarted();
                bool quiet = !File.Exists(file);
                CrashLog.WindowStarted();
                return quiet && File.ReadAllText(file).Contains("did not end normally");
            }
        );
        T(
            "problem report: the facts and the newest errors, at most 15",
            () =>
            {
                Fresh();
                bool none = CrashLog.Report(new[] { "Chilli 1" }).Contains("Chilli 1\n\nLast errors:\nnone");
                Directory.CreateDirectory(logs);
                File.WriteAllText(file, string.Concat(Enumerable.Range(10, 30).Select(i => "2026-01-01 10:00:00 e" + i + "\n  at x\n")));
                string s = CrashLog.Report(new[] { "Chilli 1" });
                CrashLog.Reset(null);
                Directory.Delete(dir, true);
                return none && s.Contains("e39") && s.Contains("e25") && !s.Contains("e24");
            }
        );
    }
}
