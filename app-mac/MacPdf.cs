using System;
using System.IO;
using System.Text;
using Foundation;
using PdfKit;

// The text of a PDF, read by the system (app/DocText.cs)
static partial class DocText
{
    const int MostPdfMs = 15000;

    static partial void SystemPdf(byte[] bytes, int most, ref string text, ref bool locked, ref bool read)
    {
        read = true;
        using var pool = new NSAutoreleasePool();
        using var data = NSData.FromArray(bytes);
        using var pdf = Open(data);
        if (pdf.IsLocked && !pdf.Unlock("") || !pdf.AllowsCopying)
        {
            locked = true;
            return;
        }
        var b = new StringBuilder();
        long end = Environment.TickCount64 + MostPdfMs;
        for (nint i = 0; i < pdf.PageCount && b.Length <= most && Environment.TickCount64 < end; i++)
        {
            using var page = pdf.GetPage(i);
            string said = page?.Text?.Trim() ?? "";
            if (said.Length > 0)
                b.Append("Page ").Append(i + 1).Append('\n').Append(said).Append("\n\n");
        }
        text = b.ToString().TrimEnd();
    }

    // The system says nothing about why it cannot open one, and the class throws a bare Exception
    static PdfDocument Open(NSData data)
    {
        PdfDocument pdf = null;
        try
        {
            pdf = new PdfDocument(data);
        }
        catch (Exception e)
        {
            throw new InvalidDataException("no PDF", e);
        }
        return pdf.Handle != IntPtr.Zero ? pdf : throw new InvalidDataException("no PDF");
    }
}
