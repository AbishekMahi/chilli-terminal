using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

// Writes pictures into a moving GIF, which every chat, browser and pull request shows. Each picture brings the 256 colours it
// uses most, so words and flat areas stay clean, and only the part that changed is written.
static class PreviewGif
{
    const int Colours = 256,
        Shades = 1 << 15, // five bits of red, green and blue
        MaxCodes = 4096,
        Slots = 8192; // more than there are codes, so that a free one is found soon

    // rgb: three bytes for each pixel. hundredths: how long the picture stays
    public static void Write(Stream to, int width, int height, IEnumerable<(byte[] Rgb, int Hundredths)> pictures)
    {
        var w = new BinaryWriter(to, Encoding.ASCII, true);
        w.Write(Encoding.ASCII.GetBytes("GIF89a"));
        w.Write((ushort)width);
        w.Write((ushort)height);
        w.Write((byte)0x70); // the colours come with each picture
        w.Write((ushort)0);
        w.Write(new byte[] { 0x21, 0xFF, 11 });
        w.Write(Encoding.ASCII.GetBytes("NETSCAPE2.0"));
        w.Write(new byte[] { 3, 1, 0, 0, 0 }); // again and again
        byte[] was = null;
        var now = new byte[width * height];
        foreach (var (rgb, hundredths) in pictures)
        {
            var (left, top, right, bottom) = Changed(was, rgb, width, height);
            w.Write(new byte[] { 0x21, 0xF9, 4, 4 });
            w.Write((ushort)Math.Clamp(hundredths, 2, 6000));
            w.Write((ushort)0);
            w.Write((byte)0x2C);
            w.Write((ushort)left);
            w.Write((ushort)top);
            w.Write((ushort)(right - left));
            w.Write((ushort)(bottom - top));
            w.Write((byte)0x87); // 256 colours of its own
            Paint(w, rgb, now, width, left, top, right, bottom);
            Pack(w, now, width, left, top, right, bottom);
            was = rgb;
        }
        w.Write((byte)0x3B);
        w.Flush();
    }

    static int Shade(byte[] rgb, int at)
    {
        return rgb[at] >> 3 << 10 | rgb[at + 1] >> 3 << 5 | rgb[at + 2] >> 3;
    }

    // Writes the colours that this part uses most and gives every pixel the nearest one.
    static void Paint(BinaryWriter w, byte[] rgb, byte[] now, int width, int left, int top, int right, int bottom)
    {
        var count = new int[Shades];
        var sum = new long[Shades, 3];
        for (int y = top; y < bottom; y++)
        for (int x = left; x < right; x++)
        {
            int at = (y * width + x) * 3,
                s = Shade(rgb, at);
            count[s]++;
            for (int k = 0; k < 3; k++)
                sum[s, k] += rgb[at + k];
        }
        var used = new List<int>();
        for (int s = 0; s < Shades; s++)
            if (count[s] > 0)
                used.Add(s);
        used.Sort((a, b) => count[b] != count[a] ? count[b].CompareTo(count[a]) : a.CompareTo(b));
        int n = Math.Min(Colours, used.Count);
        var table = new byte[Colours * 3];
        for (int i = 0; i < n; i++)
        for (int k = 0; k < 3; k++)
            table[i * 3 + k] = (byte)(sum[used[i], k] / count[used[i]]);
        w.Write(table);
        var nearest = new byte[Shades];
        for (int i = 0; i < used.Count; i++)
        {
            int s = used[i],
                best = i;
            if (i >= n)
            {
                long least = long.MaxValue;
                for (int j = 0; j < n; j++)
                {
                    long far = 0;
                    for (int k = 0; k < 3; k++)
                    {
                        long d = sum[s, k] / count[s] - table[j * 3 + k];
                        far += d * d;
                    }
                    if (far < least)
                        (least, best) = (far, j);
                }
            }
            nearest[s] = (byte)best;
        }
        for (int y = top; y < bottom; y++)
        for (int x = left; x < right; x++)
            now[y * width + x] = nearest[Shade(rgb, (y * width + x) * 3)];
    }

    // The smallest box around what is new. A picture must have one, so nothing new is one pixel.
    static (int, int, int, int) Changed(byte[] was, byte[] now, int width, int height)
    {
        if (was == null)
            return (0, 0, width, height);
        int left = width,
            top = height,
            right = 0,
            bottom = 0;
        for (int y = 0; y < height; y++)
        {
            var a = new ReadOnlySpan<byte>(was, y * width * 3, width * 3);
            var b = new ReadOnlySpan<byte>(now, y * width * 3, width * 3);
            int same = a.CommonPrefixLength(b);
            if (same == width * 3)
                continue;
            int end = width * 3;
            while (a[end - 1] == b[end - 1])
                end--;
            left = Math.Min(left, same / 3);
            right = Math.Max(right, (end + 2) / 3);
            top = Math.Min(top, y);
            bottom = y + 1;
        }
        return right == 0 ? (0, 0, 1, 1) : (left, top, right, bottom);
    }

    // The compression of the format (LZW): runs that came before get a number of their own.
    static void Pack(BinaryWriter w, byte[] all, int width, int left, int top, int right, int bottom)
    {
        const int Clear = 256,
            End = 257;
        w.Write((byte)8);
        var block = new byte[255];
        int used = 0,
            bits = 0,
            have = 0,
            size = 9,
            next = End + 1;
        var keys = new int[Slots];
        var codes = new short[Slots];
        void Put(int code)
        {
            bits |= code << have;
            have += size;
            while (have >= 8)
            {
                block[used++] = (byte)bits;
                bits >>= 8;
                have -= 8;
                if (used == 255)
                {
                    w.Write((byte)255);
                    w.Write(block);
                    used = 0;
                }
            }
        }
        Put(Clear);
        int run = -1;
        for (int y = top; y < bottom; y++)
        for (int x = left; x < right; x++)
        {
            int c = all[y * width + x];
            if (run < 0)
            {
                run = c;
                continue;
            }
            int key = (run << 8 | c) + 1,
                slot = (int)((uint)(key * 2654435761L) >> 19);
            while (keys[slot] != 0 && keys[slot] != key)
                slot = (slot + 1) & (Slots - 1);
            if (keys[slot] == key)
            {
                run = codes[slot];
                continue;
            }
            Put(run);
            run = c;
            if (next == MaxCodes)
            {
                Put(Clear);
                Array.Clear(keys);
                size = 9;
                next = End + 1;
                continue;
            }
            if (next == 1 << size)
                size++;
            keys[slot] = key;
            codes[slot] = (short)next++;
        }
        Put(run);
        // the reader counts one more here, and may need the next size for the end
        if (next == 1 << size && size < 12)
            size++;
        Put(End);
        if (have > 0)
            block[used++] = (byte)bits;
        if (used > 0)
        {
            w.Write((byte)used);
            w.Write(block, 0, used);
        }
        w.Write((byte)0);
    }
}
