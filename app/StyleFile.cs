using System;
using System.IO;
using System.Text;
using System.Text.Json;

// Theme and look files the user chose in a file dialog: what may be read and written. No window code; web/style-data.js
// decides what the content means.
static class StyleFile
{
    public const int MaxBytes = 256 * 1024;
    const int MaxName = 40;

    // the whole text, or null with a sentence for the user
    public static string Read(string path, out string error)
    {
        error = null;
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length == 0)
                error = "That file is empty or cannot be read.";
            else
            {
                // the length is checked on the open file and at most that much is read, so a file that grows stays small
                using var stream = file.OpenRead();
                var bytes = new byte[MaxBytes + 1];
                int got = stream.ReadAtLeast(bytes, bytes.Length, false);
                if (got <= MaxBytes)
                    return Encoding.UTF8.GetString(bytes, 0, got).TrimStart('\uFEFF');
                error = "That file is too large for a theme (more than 256 KB).";
            }
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            error = "That file could not be read.";
        }
        return null;
    }

    // what the save dialog offers: letters, digits, spaces, "-" and "_" of what the page sent
    public static string SuggestedName(string name)
    {
        var safe = new StringBuilder();
        foreach (char c in name ?? "")
            if (safe.Length < MaxName && (char.IsLetterOrDigit(c) || c == ' ' || c == '-' || c == '_'))
                safe.Append(c);
        string kept = safe.ToString().Trim();
        return (kept.Length > 0 ? kept : "My look") + ".chilli-look.json";
    }

    // only a look of Chilli is ever written
    public static bool IsLook(string text)
    {
        if (string.IsNullOrEmpty(text) || Encoding.UTF8.GetByteCount(text) > MaxBytes)
            return false;
        try
        {
            using var d = JsonDocument.Parse(text);
            return d.RootElement.ValueKind == JsonValueKind.Object && d.RootElement.TryGetProperty("chilliLook", out _);
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
