using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

// Writes pictures into a moving GIF, which every chat, browser and pull request shows. All pictures use the same 252 colours
// with a fixed pattern of dots between them, so what does not move stays the same, and only the part that changed is written.
static class PreviewGif
{
    const int Reds = 6,
        Greens = 7,
        Blues = 6,
        MaxCodes = 4096,
        Slots = 8192; // more than there are codes, so that a free one is found soon

    static readonly int[] Dots = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };

    // rgb: three bytes for each pixel. hundredths: how long the picture stays
    public static void Write(Stream to, int width, int height, IEnumerable<(byte[] Rgb, int Hundredths)> pictures)
    {
        var w = new BinaryWriter(to, Encoding.ASCII, true);
        w.Write(Encoding.ASCII.GetBytes("GIF89a"));
        w.Write((ushort)width);
        w.Write((ushort)height);
        w.Write((byte)0xF7); // 256 colours for all pictures
        w.Write((ushort)0);
        for (int i = 0; i < 256; i++)
        {
            int c = Math.Min(i, Reds * Greens * Blues - 1);
            w.Write((byte)(c / (Greens * Blues) * 255 / (Reds - 1)));
            w.Write((byte)(c / Blues % Greens * 255 / (Greens - 1)));
            w.Write((byte)(c % Blues * 255 / (Blues - 1)));
        }
        w.Write(new byte[] { 0x21, 0xFF, 11 });
        w.Write(Encoding.ASCII.GetBytes("NETSCAPE2.0"));
        w.Write(new byte[] { 3, 1, 0, 0, 0 }); // again and again
        byte[] was = null;
        var now = new byte[width * height];
        foreach (var (rgb, hundredths) in pictures)
        {
            for (int y = 0, at = 0; y < height; y++)
            for (int x = 0; x < width; x++, at++)
            {
                int dot = Dots[(y & 3) * 4 + (x & 3)];
                now[at] = (byte)(
                    (Step(rgb[at * 3], Reds, dot) * Greens + Step(rgb[at * 3 + 1], Greens, dot)) * Blues + Step(rgb[at * 3 + 2], Blues, dot)
                );
            }
            var (left, top, right, bottom) = Changed(was, now, width, height);
            w.Write(new byte[] { 0x21, 0xF9, 4, 4 });
            w.Write((ushort)Math.Clamp(hundredths, 2, 6000));
            w.Write((ushort)0);
            w.Write((byte)0x2C);
            w.Write((ushort)left);
            w.Write((ushort)top);
            w.Write((ushort)(right - left));
            w.Write((ushort)(bottom - top));
            w.Write((byte)0);
            Pack(w, now, width, left, top, right, bottom);
            (was, now) = (now, was ?? new byte[width * height]);
        }
        w.Write((byte)0x3B);
        w.Flush();
    }

    static int Step(byte v, int steps, int dot)
    {
        return (v * (steps - 1) * 16 + dot * 255 + 127) / (255 * 16);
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
            var a = new ReadOnlySpan<byte>(was, y * width, width);
            var b = new ReadOnlySpan<byte>(now, y * width, width);
            int same = a.CommonPrefixLength(b);
            if (same == width)
                continue;
            int end = width;
            while (a[end - 1] == b[end - 1])
                end--;
            left = Math.Min(left, same);
            right = Math.Max(right, end);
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
