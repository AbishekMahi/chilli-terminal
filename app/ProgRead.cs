using System;
using System.Diagnostics;
using System.Text;
using System.Threading.Tasks;

// What a small program prints: a list of arguments and never a shell, no window, an end after some time, and a limit for the answer.
static class ProgRead
{
    const int MaxOut = 8 * 1024 * 1024;

    // program: a full path. Null = it failed, took too long or said too much.
    public static string Text(string program, int waitMs, params string[] args)
    {
        var info = new ProcessStartInfo(program)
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
                if (!text.Wait(waitMs) || text.Result.Length > MaxOut || !p.WaitForExit(2000))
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
