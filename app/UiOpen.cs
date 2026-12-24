using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Forms;

// Files, folders and web addresses that open outside this window. Programs and scripts are never started, only shown in their
// folder.
partial class MainForm
{
    const string NotepadExe = "notepad.exe"; // the editor that is set at first

    // links in Chilli's own page: the same check as in the preview, and mailto: too
    static bool OpenExternal(string uri)
    {
        return LaunchUrl(ExternalUrl.Safe(uri, true));
    }

    // safe = what ExternalUrl.Safe returned. false = nothing was opened
    static bool LaunchUrl(string safe)
    {
        if (safe == null)
            return false;
        // in a test profile, never in a normal install, the address may go to a file instead
        string log = Profile.Name.Length > 0 ? Environment.GetEnvironmentVariable("CHILLI_TEST_OPENLOG") : null;
        try
        {
            if (!string.IsNullOrEmpty(log))
                File.AppendAllText(log, safe + "\n");
            else
                OpenWeb(safe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    // "Open in external editor", "Open with default app" and "Show in folder" of the file menus
    void OpenWith(string path, string mode)
    {
        try
        {
            if (!SafePath.IsPlainFilePath(path) || !(File.Exists(path) || Directory.Exists(path)))
            {
                PostToast("Only existing files on a local drive can be opened");
                return;
            }
            if (mode == "external" && File.Exists(path))
            {
                OpenInEditor(path);
                return;
            }
            if (mode == "default" && !FileKind.IsRisky(Path.GetExtension(path)))
            {
                OpenFile(path);
                return;
            }
            if (mode == "default")
                PostToast("Programs and scripts are never started from Chilli: shown in " + (Os.Mac ? "Finder" : "Explorer") + " instead.");
            ShowFile(path);
        }
        catch (Exception ex)
        {
            PostToast("Could not open: " + ex.Message);
        }
    }

    void RevealFile(string path)
    {
        try
        {
            if (SafePath.IsLocalDrivePath(path) && (Directory.Exists(path) || File.Exists(path)))
                ShowFile(path);
        }
        catch { }
    }

    // a path clicked in a terminal, or given on the command line
    void OpenPath(string path, string cwd)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;
        try
        {
            path = FullPath(path, cwd);
            if (!SafePath.IsPlainFilePath(path))
            {
                PostToast("Only local drive paths are opened (not network or device paths)");
                return;
            }
            if (Directory.Exists(path))
            {
                ShowFile(path);
                return;
            }
            if (!File.Exists(path))
            {
                PostToast("Not found: " + path);
                return;
            }
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (FileKind.IsMarkdown(ext))
            {
                PostAction("open:" + path); // Chilli's own viewer
                return;
            }
            string editor = CfgStr("editor", "");
            if (editor.Length > 0 && editor != NotepadExe)
                OpenInEditor(path);
            else if (FileKind.IsRisky(ext))
                ShowFile(path);
            else
                OpenFile(path);
        }
        catch { }
    }

    string FullPath(string path, string cwd)
    {
        path = path.Trim().Trim('"', '\'', '(', ')', '[', ']', ',', ';');
        if (!Os.Mac)
            path = path.Replace('/', '\\');
        else if (path.StartsWith("~/"))
            path = Path.Combine(StartDir("~"), path.Substring(2));
        if (!Path.IsPathRooted(path))
            path = Path.Combine(SafePath.IsLocalDrivePath(cwd) ? cwd : StartDir(""), path);
        return Path.GetFullPath(path);
    }

    // the paths of the chosen files are pasted into the session, or into the message box above it
    void PickFiles(int id, string dir, bool box)
    {
        using (
            var dialog = new OpenFileDialog
            {
                Multiselect = true,
                Title = "Attach files to the session",
                CheckFileExists = true,
            }
        )
        {
            if (SafePath.IsLocalDrivePath(dir) && Directory.Exists(dir))
                dialog.InitialDirectory = dir;
            if (AskDialog(dialog) != DialogResult.OK)
                return;
            var text = new StringBuilder();
            foreach (string file in dialog.FileNames)
                text.Append(Q(file)).Append(' ');
            PostNow(
                new
                {
                    t = "paste",
                    id,
                    text = text.ToString(),
                    box,
                }
            );
        }
    }

#if !MAC
    // Mac: app-mac/UiMac.cs
    static void OpenFile(string path)
    {
        ShellOpen(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    static void OpenWeb(string url)
    {
        ShellOpen(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    static void ShowFile(string path)
    {
        string arguments = (Directory.Exists(path) ? "\"" : "/select,\"") + path + "\"";
        ShellOpen(new ProcessStartInfo(ProgPath.Explorer, arguments) { UseShellExecute = true });
    }

    void OpenInEditor(string path)
    {
        ShellOpen(new ProcessStartInfo(CfgStr("editor", NotepadExe), "\"" + path + "\"") { UseShellExecute = true });
    }
#endif
}
