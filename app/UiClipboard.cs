using System.Drawing.Imaging;
using System.Text;
using System.Windows.Forms;

// Pasting on Windows: text, copied files as paths, or a picture as the path of a saved PNG file. Mac: app-mac/UiMac.cs.
partial class MainForm
{
    static string Q(string path)
    {
        return path.Contains(' ') ? "\"" + path + "\"" : path;
    }

    string ClipboardPayload()
    {
        try
        {
            if (Clipboard.ContainsFileDropList())
            {
                var text = new StringBuilder();
                foreach (string file in Clipboard.GetFileDropList())
                    text.Append(Q(file)).Append(' ');
                return text.ToString().TrimEnd();
            }
            if (Clipboard.ContainsText())
                return Clipboard.GetText();
            if (Clipboard.ContainsImage())
            {
                string file = PasteFiles.Next();
                using (var picture = Clipboard.GetImage())
                    picture.Save(file, ImageFormat.Png);
                return Q(file) + " ";
            }
        }
        catch { } // another program holds the clipboard, or it holds something odd
        return "";
    }
}
