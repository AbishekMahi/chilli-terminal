using System;
using System.IO;

// The user's background picture: what is taken, and the one copy Chilli keeps. No window code. The content decides what a
// file is, never its name, and both the size of the file and its size in pixels are limited before anything is decoded.
static class Wallpaper
{
    public const int MaxBytes = 10 * 1024 * 1024;
    public const long MaxPixels = 24_000_000;
    const int MaxSide = 12_000;
    public const string FileName = "background.img";

    // "image/png", "image/jpeg" or "image/webp" with its size in pixels, or null
    public static string Kind(byte[] b, out int width, out int height)
    {
        width = height = 0;
        if (b == null || b.Length < 30)
            return null;
        string kind = null;
        if (b.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }) && Is(b, 12, "IHDR"))
        {
            width = Big(b, 16, 4);
            height = Big(b, 20, 4);
            kind = "image/png";
        }
        else if (b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF)
            kind = Jpeg(b, out width, out height) ? "image/jpeg" : null;
        else if (Is(b, 0, "RIFF") && Is(b, 8, "WEBP"))
            kind = Webp(b, out width, out height) ? "image/webp" : null;
        return kind != null && width > 0 && height > 0 && width <= MaxSide && height <= MaxSide && (long)width * height <= MaxPixels
            ? kind
            : null;
    }

    static bool Is(byte[] b, int at, string text)
    {
        for (int i = 0; i < text.Length; i++)
            if (b[at + i] != text[i])
                return false;
        return true;
    }

    static int Big(byte[] b, int at, int count)
    {
        long n = 0;
        for (int i = 0; i < count; i++)
            n = n << 8 | b[at + i];
        return n > int.MaxValue ? int.MaxValue : (int)n;
    }

    static int Little(byte[] b, int at, int count)
    {
        int n = 0;
        for (int i = count - 1; i >= 0; i--)
            n = n << 8 | b[at + i];
        return n;
    }

    // the size is in the first "start of frame" segment
    static bool Jpeg(byte[] b, out int width, out int height)
    {
        width = height = 0;
        int at = 2;
        while (at + 9 < b.Length && b[at] == 0xFF)
        {
            byte mark = b[at + 1];
            if (mark == 0xFF)
            {
                at++; // fill byte
                continue;
            }
            if (mark >= 0xC0 && mark <= 0xCF && mark != 0xC4 && mark != 0xC8 && mark != 0xCC)
            {
                height = Big(b, at + 5, 2);
                width = Big(b, at + 7, 2);
                return true;
            }
            int length = Big(b, at + 2, 2);
            if (length < 2)
                return false;
            at += 2 + length;
        }
        return false;
    }

    static bool Webp(byte[] b, out int width, out int height)
    {
        width = height = 0;
        if (Is(b, 12, "VP8 ") && b[23] == 0x9D && b[24] == 0x01 && b[25] == 0x2A)
        {
            width = Little(b, 26, 2) & 0x3FFF;
            height = Little(b, 28, 2) & 0x3FFF;
        }
        else if (Is(b, 12, "VP8L") && b[20] == 0x2F)
        {
            int bits = Little(b, 21, 4);
            width = (bits & 0x3FFF) + 1;
            height = (bits >> 14 & 0x3FFF) + 1;
        }
        else if (Is(b, 12, "VP8X"))
        {
            width = Little(b, 24, 3) + 1;
            height = Little(b, 27, 3) + 1;
        }
        return width > 0 && height > 0;
    }

    // the bytes of a picture that may be used, or null with a sentence for the user
    public static byte[] Read(string path, out string error)
    {
        error = "That file could not be read.";
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists)
                return null;
            using var stream = file.OpenRead();
            if (stream.Length > MaxBytes)
            {
                error = "That picture is too large (more than 10 MB).";
                return null;
            }
            var bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            if (Kind(bytes, out _, out _) == null)
            {
                error = "Choose a PNG, JPEG or WebP picture of at most 24 million pixels.";
                return null;
            }
            error = null;
            return bytes;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static void Store(string folder, byte[] bytes)
    {
        string path = Path.Combine(folder, FileName),
            tmp = path + ".tmp";
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(tmp, bytes);
        File.Move(tmp, path, true);
    }

    // the kept copy as the page shows it, or null; it is checked again, since anything can write into the folder
    public static string Load(string folder)
    {
        byte[] bytes = Read(Path.Combine(folder, FileName), out _);
        return bytes == null ? null : "data:" + Kind(bytes, out _, out _) + ";base64," + Convert.ToBase64String(bytes);
    }

    public static void Remove(string folder)
    {
        try
        {
            File.Delete(Path.Combine(folder, FileName));
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { } // not there, or held open: the next one replaces it
    }
}
