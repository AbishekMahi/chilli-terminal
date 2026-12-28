using System;
using System.IO;

// Theme and look files chosen in a dialog (app\StyleFile.cs).
static class StyleFileTests
{
    public static void Run(Action<string, Func<bool>> T)
    {
        string dir = Directory.CreateTempSubdirectory("chilli-style").FullName;
        string Put(string name, byte[] bytes)
        {
            string path = Path.Combine(dir, name);
            File.WriteAllBytes(path, bytes);
            return path;
        }
        T("theme file: text is read without the mark at the start", () =>
            StyleFile.Read(Put("a", new byte[] { 0xEF, 0xBB, 0xBF, (byte)'a', (byte)'=' }), out string e) == "a=" && e == null
        );
        T("theme file: more than 256 KB is refused", () =>
            StyleFile.Read(Put("big", new byte[StyleFile.MaxBytes + 1]), out string e) == null && e.Contains("too large")
        );
        T("theme file: empty and missing are refused", () =>
            StyleFile.Read(Put("none", new byte[0]), out string a) == null
            && a != null
            && StyleFile.Read(Path.Combine(dir, "missing"), out string b) == null
            && b != null
        );
        T("theme file: a folder is refused", () => StyleFile.Read(dir, out string e) == null && e != null);
        T("theme file: the offered name holds no path", () =>
            StyleFile.SuggestedName("../../etc/pass:wd\u202e") == "etcpasswd.chilli-look.json"
            && StyleFile.SuggestedName("/") == "My look.chilli-look.json"
            && StyleFile.SuggestedName(null) == "My look.chilli-look.json"
            && StyleFile.SuggestedName(new string('a', 500)).Length < 80
        );
        T("theme file: only a look of Chilli is written", () => StyleFile.IsLook("{\"chilliLook\":1,\"theme\":{}}"));
        foreach (var bad in new[] { null, "", "#!/bin/sh\nrm -rf ~", "[1]", "{\"a\":1}", "{\"chilliLook\":1", new string(' ', 300_000) })
            T("theme file: not written: " + (bad == null ? "null" : bad.Length + " characters"), () => !StyleFile.IsLook(bad));
    }
}
