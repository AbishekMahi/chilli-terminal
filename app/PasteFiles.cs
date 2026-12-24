using System;
using System.IO;

// Pasted pictures become files in the temp folder, so a program in a terminal gets a path. Files older than a week are removed.
static class PasteFiles
{
    const int KeepDays = 7;

    public static string Next()
    {
        string dir = Path.Combine(Path.GetTempPath(), "Chilli", "paste");
        Os.PrivateDir(dir);
        foreach (var old in new DirectoryInfo(dir).GetFiles("*.png"))
            if (old.LastWriteTime < DateTime.Now.AddDays(-KeepDays))
                try
                {
                    old.Delete();
                }
                catch { } // in use: next time
        return Path.Combine(dir, "img-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".png");
    }
}
