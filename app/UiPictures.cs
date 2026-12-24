using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

// Smaller copies of pictures on Windows, as data addresses for the page. Mac: app-mac/UiMac.cs.
partial class MainForm
{
    const long JpegQuality = 78;
    static readonly ImageCodecInfo JpegEncoder = ImageCodecInfo.GetImageEncoders().First(e => e.MimeType == "image/jpeg");

    static string Shrink(Image picture, int max)
    {
        double scale = Math.Min(1.0, (double)max / Math.Max(picture.Width, picture.Height));
        int w = Math.Max(1, (int)(picture.Width * scale)),
            h = Math.Max(1, (int)(picture.Height * scale));
        using (var small = new Bitmap(w, h))
        {
            using (var g = Graphics.FromImage(small))
            {
                g.Clear(Color.White); // JPEG has no transparent parts
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(picture, 0, 0, w, h);
            }
            using (var options = new EncoderParameters(1))
            using (var jpeg = new MemoryStream())
            {
                options.Param[0] = new EncoderParameter(Encoder.Quality, JpegQuality);
                small.Save(jpeg, JpegEncoder, options);
                return "data:image/jpeg;base64," + Convert.ToBase64String(jpeg.GetBuffer(), 0, (int)jpeg.Length);
            }
        }
    }

    static string ImgFromBase64(string b64, int max = ChatPicturePx)
    {
        try
        {
            using (var bytes = new MemoryStream(Convert.FromBase64String(b64)))
            using (var picture = Image.FromStream(bytes))
                return Shrink(picture, max);
        }
        catch
        {
            return null;
        }
    }

    // w, h = the size of the picture itself; null or an exception = not a picture
    static string SmallPicture(string path, int max, out int w, out int h)
    {
        using (var picture = Image.FromFile(path))
        {
            w = picture.Width;
            h = picture.Height;
            return Shrink(picture, max);
        }
    }
}
