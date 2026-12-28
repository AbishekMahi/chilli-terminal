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
}
