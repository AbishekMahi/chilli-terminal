using System.Drawing;
using System.IO;
using System.Text.Json;

// window.json: where the window was when it was closed. The window decides whether that place is still on a screen.
static class WindowPlace
{
    static string FilePath
    {
        get { return Path.Combine(Profile.RoamingDir, "window.json"); }
    }

    public static void Save(int x, int y, int width, int height, bool max)
    {
        try
        {
            Directory.CreateDirectory(Profile.RoamingDir);
            string json = JsonSerializer.Serialize(
                new
                {
                    X = x,
                    Y = y,
                    Width = width,
                    Height = height,
                    max,
                }
            );
            SafeFile.WriteAtomic(FilePath, json);
        }
        catch { } // the window then opens at the default place
    }

    // null = never saved, or not readable
    public static Rectangle? Load(out bool max)
    {
        max = false;
        try
        {
            string json = SafeFile.ReadValid(FilePath, SafeFile.IsJsonObject);
            if (json == null)
                return null;
            var place = JsonSerializer.Deserialize<JsonElement>(json);
            int Number(string key) => place.GetProperty(key).GetInt32();
            var bounds = new Rectangle(Number("X"), Number("Y"), Number("Width"), Number("Height"));
            max = place.GetProperty("max").GetBoolean();
            return bounds;
        }
        catch
        {
            return null;
        }
    }
}
