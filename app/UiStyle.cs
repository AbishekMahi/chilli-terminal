using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

// Settings > Appearance: choosing a theme file to bring in, and saving a look to one. The user picks the file in the system's
// dialog, so the page never names a path.
partial class MainForm
{
    void OpenStyleFile()
    {
        string path;
        using (
            var dialog = new OpenFileDialog
            {
                Title = "Import a theme (iTerm2, Windows Terminal, Ghostty or Chilli)",
                CheckFileExists = true,
            }
        )
        {
            if (AskDialog(dialog) != DialogResult.OK)
                return;
            path = dialog.FileName;
        }
        Task.Run(() =>
        {
            string text = StyleFile.Read(path, out string error);
            // the page gets the name of the file, not where it lies
            PostLater(
                new
                {
                    t = "styleFile",
                    name = Path.GetFileName(path),
                    text,
                    error,
                }
            );
        });
    }

    void SaveStyleFile(string name, string text)
    {
        if (!StyleFile.IsLook(text))
            return;
        string path;
        using (
            var dialog = new SaveFileDialog
            {
                Title = "Save this look",
                FileName = StyleFile.SuggestedName(name),
                OverwritePrompt = true,
                AddExtension = false,
                Filter = "Chilli look|*.chilli-look.json|All files|*.*",
            }
        )
        {
            if (AskDialog(dialog) != DialogResult.OK)
                return;
            path = dialog.FileName;
        }
        Task.Run(() =>
        {
            try
            {
                File.WriteAllText(path, text);
                PostLater(new { t = "toast", text = "Saved " + Path.GetFileName(path) });
            }
            catch (System.Exception ex) when (ex is IOException || ex is System.UnauthorizedAccessException)
            {
                PostLater(new { t = "toast", text = "Could not save the look. Save it in another folder." });
            }
        });
    }

    // the background picture: the user picks it in the system's dialog, Chilli keeps a copy under a fixed name
    void PickWallpaper()
    {
        string path;
        using (var dialog = new OpenFileDialog { Title = "Choose a background picture (PNG, JPEG or WebP)", CheckFileExists = true })
        {
            if (AskDialog(dialog) != DialogResult.OK)
                return;
            path = dialog.FileName;
        }
        Task.Run(() => PostLater(WallMessage(UseWallpaper(path), true)));
    }

    readonly object wallGate = new object();

    // null = done, else a sentence for the user. Not on the window's thread
    string UseWallpaper(string path, bool byAgent = false)
    {
        byte[] bytes = Wallpaper.Read(path, out string error);
        if (bytes != null)
            try
            {
                lock (wallGate)
                    Wallpaper.Store(CfgDir, bytes, byAgent);
            }
            catch (System.Exception ex) when (ex is IOException || ex is System.UnauthorizedAccessException)
            {
                error = "The picture could not be copied. Check that the disk has room.";
            }
        return error;
    }

    // picked: a new choice, not the picture that was already there
    object WallMessage(string error, bool picked)
    {
        lock (wallGate)
            return new
            {
                t = "wall",
                data = error == null ? Wallpaper.Load(CfgDir) : null,
                error,
                picked,
                before = Wallpaper.HasBefore(CfgDir),
            };
    }

    void WallpaperBack()
    {
        Task.Run(() =>
        {
            string error = null;
            try
            {
                lock (wallGate)
                    if (!Wallpaper.Back(CfgDir))
                        error = "The picture before is not there any more.";
            }
            catch (System.Exception ex) when (ex is IOException || ex is System.UnauthorizedAccessException)
            {
                error = "The picture could not be copied. Check that the disk has room.";
            }
            PostLater(WallMessage(error, true));
        });
    }

    // chilli-cli ui background FILE
    string BackgroundFromAgent(string path)
    {
        if (!UiAgentCore.OnThisDisk(path))
            return UiAgentCore.Fail("bad_request", "the picture must be a file on a fixed drive of this computer, not behind a link; copy it first");
        string error = UseWallpaper(path, true);
        if (error != null)
            return UiAgentCore.Fail("bad_request", error);
        PostLater(WallMessage(null, true));
        return UiAgentCore.Ok(new { shown = true });
    }

    void SendWallpaper()
    {
        Task.Run(() => PostLater(WallMessage(null, false)));
    }

    void DropWallpaper()
    {
        Task.Run(() =>
        {
            lock (wallGate)
                Wallpaper.Remove(CfgDir);
        });
    }
}
