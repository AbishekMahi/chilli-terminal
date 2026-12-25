using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

// Writes pictures (JPEG) one after the other into a video file (AVI with "MJPG"), which Windows, macOS and VLC play. The
// number of pictures in a second is fixed; an empty one stands for "the same as before".
sealed class PreviewVideo : IDisposable
{
    const int HeaderBytes = 224,
        KeyFrame = 0x10;
    public const long MaxBytes = 300L << 20;

    readonly FileStream file;
    readonly BinaryWriter w;
    readonly List<KeyValuePair<int, int>> index = new List<KeyValuePair<int, int>>(); // where and how long
    readonly int width,
        height,
        fps;
    int largest;

    public PreviewVideo(string path, int width, int height, int fps)
    {
        this.width = width;
        this.height = height;
        this.fps = fps;
        file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read);
        w = new BinaryWriter(file, Encoding.ASCII, true);
        w.Write(new byte[HeaderBytes]);
    }

    public int Frames => index.Count;
    public bool Full => file.Length >= MaxBytes;
    public double Seconds => index.Count / (double)fps;

    // null or nothing = the picture before it stays
    public void Add(byte[] jpeg)
    {
        int n = jpeg?.Length ?? 0;
        index.Add(new KeyValuePair<int, int>((int)(file.Position - HeaderBytes + 4), n));
        Tag("00dc");
        w.Write(n);
        if (n > 0)
            w.Write(jpeg);
        if (n % 2 == 1)
            w.Write((byte)0);
        largest = Math.Max(largest, n);
    }

    void Tag(string s)
    {
        w.Write(Encoding.ASCII.GetBytes(s));
    }

    // The sizes are known only at the end, so the header is written last.
    public void Dispose()
    {
        try
        {
            long moviEnd = file.Position;
            Tag("idx1");
            w.Write(index.Count * 16);
            foreach (var x in index)
            {
                Tag("00dc");
                w.Write(x.Value > 0 ? KeyFrame : 0);
                w.Write(x.Key);
                w.Write(x.Value);
            }
            long end = file.Position;
            file.Position = 0;
            Tag("RIFF");
            w.Write((int)(end - 8));
            Tag("AVI LIST");
            w.Write(192);
            Tag("hdrlavih");
            w.Write(56);
            w.Write(1000000 / fps);
            w.Write(largest * fps);
            w.Write(0);
            w.Write(KeyFrame); // it has an index
            w.Write(index.Count);
            w.Write(0);
            w.Write(1);
            w.Write(largest);
            w.Write(width);
            w.Write(height);
            w.Write(new byte[16]);
            Tag("LIST");
            w.Write(116);
            Tag("strlstrh");
            w.Write(56);
            Tag("vidsMJPG");
            w.Write(0);
            w.Write(0);
            w.Write(0);
            w.Write(1);
            w.Write(fps);
            w.Write(0);
            w.Write(index.Count);
            w.Write(largest);
            w.Write(-1);
            w.Write(0);
            w.Write((short)0);
            w.Write((short)0);
            w.Write((short)width);
            w.Write((short)height);
            Tag("strf");
            w.Write(40);
            w.Write(40);
            w.Write(width);
            w.Write(height);
            w.Write((short)1);
            w.Write((short)24);
            Tag("MJPG");
            w.Write(width * height * 3);
            w.Write(new byte[16]);
            Tag("LIST");
            w.Write((int)(moviEnd - file.Position - 4));
            Tag("movi");
            if (file.Position != HeaderBytes)
                throw new InvalidOperationException("video header: " + file.Position);
        }
        finally
        {
            w.Dispose();
            file.Dispose();
        }
    }
}
