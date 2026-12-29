using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

// The text of a file for the chat: text and tables, PDF (PdfText.cs), Word, Excel, PowerPoint, OpenDocument, EPUB and RTF.
// Files are hostile: nothing in them is run, no address in them is opened, and size, depth and time have a limit.
static partial class DocText
{
    public const int MaxBytes = 32 * 1024 * 1024;
    const int MostUnpacked = 64 * 1024 * 1024, // characters or bytes of all parts together
        MostParts = 400,
        MostColumns = 200;
    const string Left = "\n[The rest of this file is left out, because it is too long for a chat]";

    // most: characters. why: a short code the page knows (chat-core.js) when the answer is null
    public static string Read(string name, byte[] bytes, int most, out string why)
    {
        why = null;
        if (bytes.Length > MaxBytes)
        {
            why = "large";
            return null;
        }
        try
        {
            string text;
            var start = bytes.AsSpan();
            // a text that only speaks of a PDF is not one
            if (IsPdf(bytes) && (start.StartsWith("%PDF-"u8) || name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)))
                text = Pdf(bytes, most, out why);
            else if (start.StartsWith("PK\u0003\u0004"u8))
                text = Zip(bytes, most);
            else if (start.StartsWith(new byte[] { 0xd0, 0xcf, 0x11, 0xe0 }))
                (text, why) = (null, "olddoc"); // Word and Excel before 2007, or a file with a password
            else if (start.StartsWith("{\\rtf"u8))
                text = Rtf(Encoding.Latin1.GetString(bytes));
            else
                text = Plain(bytes);
            if (text == null)
            {
                why ??= "nottext";
                return null;
            }
            text = text.Replace("\r\n", "\n").Replace("\0", "");
            if (text.Trim().Length == 0 && bytes.Length > 0)
            {
                why = "notext";
                return null;
            }
            return text.Length <= most ? text : most <= Left.Length ? "" : ChatCore.Cut(text, most - Left.Length) + Left;
        }
        catch (Exception e)
            when (e is InvalidDataException
                || e is XmlException
                || e is IOException
                || e is FormatException
                || e is ArgumentException
                || e is InvalidOperationException
                || e is NotSupportedException
                || e is OverflowException
                || e is IndexOutOfRangeException
                || e is KeyNotFoundException
                || e is InvalidCastException
            )
        {
            why = "broken";
            return null;
        }
    }

    public static bool IsPdf(byte[] bytes)
    {
        return bytes.AsSpan(0, Math.Min(bytes.Length, 1024)).IndexOf("%PDF-"u8) >= 0;
    }

    // A Mac has a reader of its own (app-mac/MacPdf.cs)
    static partial void SystemPdf(byte[] bytes, int most, ref string text, ref bool locked, ref bool read);

    public static string Pdf(byte[] bytes, int most, out string why)
    {
        why = null;
        string text = null;
        bool locked = false,
            read = false;
        SystemPdf(bytes, most, ref text, ref locked, ref read);
        if (!read)
            text = PdfText.Read(bytes, most, out locked);
        if (locked)
            why = "locked";
        else if (string.IsNullOrWhiteSpace(text))
            why = "scan"; // pictures of pages
        return why == null ? text : null;
    }

    // ---------------- text ----------------
    static string Plain(byte[] bytes)
    {
        if (bytes.AsSpan().StartsWith(new byte[] { 0xff, 0xfe }))
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.AsSpan().StartsWith(new byte[] { 0xfe, 0xff }))
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        string text = ChatCore.FileText(bytes);
        if (text != null)
            return text;
        // tables saved by Excel are often in the old letters of Windows; a file with control characters is no text
        return bytes.Any(b => b < 32 && b != 9 && b != 10 && b != 12 && b != 13 || b == 127)
            ? null
            : CodePagesEncodingProvider.Instance.GetEncoding(1252).GetString(bytes);
    }

    static readonly Regex RtfPart = new Regex(@"\\'([0-9a-fA-F]{2})|\\u(-?\d{1,6}) ?\??|\\([a-zA-Z]{1,32})(-?\d{1,9})? ?|\\([^a-zA-Z])|([{}])|[\r\n]+|([^\\{}\r\n]+)", RegexOptions.CultureInvariant);
    static readonly HashSet<string> RtfHidden = new HashSet<string> { "fonttbl", "colortbl", "stylesheet", "info", "pict", "object", "themedata", "datastore", "listtable", "listoverridetable", "rsidtbl", "generator", "latentstyles", "fldinst", "xmlnstbl" };

    static string Rtf(string s)
    {
        var b = new StringBuilder();
        var hidden = new Stack<bool>();
        bool hide = false;
        foreach (Match m in RtfPart.Matches(s))
        {
            if (m.Groups[6].Success)
            {
                if (m.Value == "{")
                    hidden.Push(hide);
                else if (hidden.Count > 0)
                    hide = hidden.Pop();
                continue;
            }
            string word = m.Groups[3].Value;
            if (RtfHidden.Contains(word) || m.Groups[5].Value == "*")
                hide = true;
            if (hide)
                continue;
            if (m.Groups[1].Success)
                b.Append(CodePagesEncodingProvider.Instance.GetEncoding(1252).GetString(new[] { Convert.ToByte(m.Groups[1].Value, 16) }));
            else if (m.Groups[2].Success)
                b.Append((char)(ushort)int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
            else if (word.Length > 0)
                b.Append(word is "par" or "line" or "row" ? "\n" : word is "tab" or "cell" ? "\t" : "");
            else if (m.Groups[5].Success)
                b.Append(m.Groups[5].Value is "\\" or "{" or "}" ? m.Groups[5].Value : m.Groups[5].Value == "~" ? " " : m.Groups[5].Value is "\n" or "\r" ? "\n" : "");
            else
                b.Append(m.Groups[7].Value);
        }
        return b.ToString();
    }

    // ---------------- files that are a zip ----------------
    sealed class Parts
    {
        public ZipArchive Zip;
        int left = MostUnpacked;

        public string Text(string name)
        {
            var entry = Zip.GetEntry(name);
            return entry == null ? null : Text(entry);
        }

        // the size a zip names can be a lie, so what comes out is counted
        public string Text(ZipArchiveEntry entry)
        {
            using var from = new StreamReader(entry.Open(), Encoding.UTF8, true);
            var b = new StringBuilder();
            var some = new char[16384];
            for (int n; (n = from.Read(some, 0, some.Length)) > 0; )
            {
                if ((left -= n) < 0)
                    throw new InvalidDataException("too much in this file");
                b.Append(some, 0, n);
            }
            return b.ToString();
        }

        public XmlReader Xml(string name)
        {
            string text = Text(name);
            return text == null ? null : Reader(text);
        }
    }

    static XmlReader Reader(string xml)
    {
        return XmlReader.Create(
            new StringReader(xml),
            new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null,
                CheckCharacters = false,
            }
        );
    }

    static string Zip(byte[] bytes, int most)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        var parts = new Parts { Zip = zip };
        if (zip.GetEntry("word/document.xml") != null)
            return Flow(parts.Xml("word/document.xml"), most);
        if (zip.GetEntry("xl/workbook.xml") != null)
            return Sheets(parts, most);
        if (zip.GetEntry("ppt/presentation.xml") != null)
            return Slides(parts, most);
        if (zip.GetEntry("META-INF/container.xml") != null && zip.Entries.Any(e => e.FullName.EndsWith(".opf", StringComparison.OrdinalIgnoreCase)))
            return Book(parts, most);
        return zip.GetEntry("content.xml") != null ? Flow(parts.Xml("content.xml"), most) : null;
    }

    // Word and OpenDocument: the paragraphs and tables, as they follow each other. Cells of a row stand on one line
    static string Flow(XmlReader x, int most)
    {
        var b = new StringBuilder();
        int cells = 0; // how deep in cells: their paragraphs do not end the line
        bool take = false,
            gone = false; // text that was deleted, but is kept to look at the changes
        using (x)
            while (b.Length <= most && x.Read())
            {
                string n = x.LocalName;
                if (x.NodeType == XmlNodeType.Element)
                {
                    if (n is "del" or "tracked-changes" && !x.IsEmptyElement)
                        gone = true;
                    take |= n == "t" || n is "p" or "h" && x.Prefix == "text" && !x.IsEmptyElement;
                    if (n is "tc" or "table-cell" && !x.IsEmptyElement)
                        cells++;
                    if (n == "tab")
                        b.Append('\t');
                    else if (n is "br" or "line-break" or "cr")
                        b.Append(cells > 0 ? ' ' : '\n');
                    else if (n == "s" && x.Prefix == "text")
                        b.Append(' ');
                }
                else if (x.NodeType == XmlNodeType.EndElement)
                {
                    if (n is "del" or "tracked-changes")
                        gone = false;
                    if (n == "t")
                        take = false;
                    if (n is "p" or "h")
                    {
                        take = false;
                        b.Append(cells > 0 ? ' ' : '\n');
                    }
                    if (n is "tc" or "table-cell")
                    {
                        cells = Math.Max(0, cells - 1);
                        b.Append("| ");
                    }
                    if (n is "tr" or "table-row")
                        b.Append('\n');
                }
                else if (take && !gone && x.NodeType is XmlNodeType.Text or XmlNodeType.SignificantWhitespace or XmlNodeType.Whitespace && take && !gone)
                    b.Append(x.Value);
            }
        return Regex.Replace(b.ToString(), "\n{3,}", "\n\n").Trim();
    }

    static string Slides(Parts parts, int most)
    {
        var b = new StringBuilder();
        for (int i = 1; i <= MostParts && b.Length <= most; i++)
        {
            var x = parts.Xml("ppt/slides/slide" + i + ".xml");
            if (x == null)
                break;
            b.Append("Slide ").Append(i).Append('\n').Append(Flow(x, most)).Append("\n\n");
        }
        return b.ToString().Trim();
    }

    static string Book(Parts parts, int most)
    {
        var b = new StringBuilder();
        foreach (
            var e in parts
                .Zip.Entries.Where(e => Regex.IsMatch(e.FullName, @"\.x?html?\z", RegexOptions.IgnoreCase))
                .OrderBy(e => Regex.Replace(e.FullName, @"\d{1,9}", m => m.Value.PadLeft(10, '0')), StringComparer.Ordinal)
                .Take(MostParts)
        )
        {
            if (b.Length > most)
                break;
            b.Append(new ChatPage.HtmlText(parts.Text(e), false).Read().text).Append("\n\n");
        }
        return b.ToString().Trim();
    }

    // ---------------- Excel ----------------
    static string Sheets(Parts parts, int most)
    {
        var shared = new List<string>();
        using (var x = parts.Xml("xl/sharedStrings.xml"))
        {
            StringBuilder one = null;
            int spoken = 0; // how a word is said in Japanese stands beside it
            while (x != null && x.Read())
                if (x.NodeType == XmlNodeType.Element && x.LocalName == "si")
                {
                    one = new StringBuilder();
                    if (x.IsEmptyElement)
                        shared.Add("");
                }
                else if (x.LocalName == "rPh" && !x.IsEmptyElement)
                    spoken += x.NodeType == XmlNodeType.Element ? 1 : -1;
                else if (x.NodeType is XmlNodeType.Text or XmlNodeType.SignificantWhitespace && spoken == 0)
                    one?.Append(x.Value);
                else if (x.NodeType == XmlNodeType.EndElement && x.LocalName == "si")
                    shared.Add(one.ToString());
        }
        var dates = Dates(parts);
        var files = new Dictionary<string, string>();
        using (var x = parts.Xml("xl/_rels/workbook.xml.rels"))
            while (x != null && x.Read())
                if (x.NodeType == XmlNodeType.Element && x.GetAttribute("Id") is string id && x.GetAttribute("Target") is string to)
                    files[id] = to.StartsWith('/') ? to.Substring(1) : "xl/" + to;
        var sheets = new List<(string name, string file)>();
        using (var x = parts.Xml("xl/workbook.xml"))
            while (x.Read())
                if (x.NodeType == XmlNodeType.Element && x.LocalName == "sheet" && sheets.Count < MostParts)
                {
                    string id = x.GetAttribute("id", "http://schemas.openxmlformats.org/officeDocument/2006/relationships") ?? "";
                    sheets.Add((x.GetAttribute("name") ?? "", files.GetValueOrDefault(id, "xl/worksheets/sheet" + (sheets.Count + 1) + ".xml")));
                }
        var b = new StringBuilder();
        foreach (var (name, file) in sheets)
        {
            if (b.Length > most)
                break;
            using var x = parts.Xml(file);
            if (x == null)
                continue;
            b.Append("Sheet: ").Append(TextClean.Clean(name, 80)).Append('\n');
            Rows(x, shared, dates, b, most);
            b.Append('\n');
        }
        return b.ToString().Trim();
    }

    // One line for each row, as in a CSV file; a column without a value keeps its place
    static void Rows(XmlReader x, List<string> shared, bool[] dates, StringBuilder b, int most)
    {
        int column = 0,
            written = 0;
        string type = "";
        bool date = false,
            take = false;
        var value = new StringBuilder();
        while (b.Length <= most && x.Read())
        {
            string n = x.LocalName;
            if (x.NodeType == XmlNodeType.Element)
            {
                if (n == "row")
                    column = written = 0;
                else if (n == "c")
                {
                    int named = Column(x.GetAttribute("r"));
                    column = named > 0 ? named : column + 1;
                    type = x.GetAttribute("t") ?? "";
                    date = int.TryParse(x.GetAttribute("s"), out int style) && style >= 0 && style < dates.Length && dates[style];
                    value.Clear();
                }
                else if (n is "v" or "t")
                    take = !x.IsEmptyElement;
            }
            else if (x.NodeType == XmlNodeType.EndElement)
            {
                if (n is "v" or "t")
                    take = false;
                else if (n == "c" && value.Length > 0 && column <= MostColumns)
                {
                    for (written = Math.Max(written, 1); written < column; written++)
                        b.Append(',');
                    b.Append(Cell(value.ToString(), type, date, shared));
                }
                else if (n == "row")
                    b.Append('\n');
            }
            else if (take && x.NodeType is XmlNodeType.Text or XmlNodeType.SignificantWhitespace && take)
                value.Append(x.Value);
        }
    }

    static int Column(string cell)
    {
        int n = 0;
        foreach (char c in cell ?? "")
        {
            if (c < 'A' || c > 'Z' || n > 20000)
                break;
            n = n * 26 + c - 'A' + 1;
        }
        return n;
    }

    static string Cell(string v, string type, bool date, List<string> shared)
    {
        if (type == "s")
            v = int.TryParse(v, out int i) && i >= 0 && i < shared.Count ? shared[i] : "";
        else if (type == "b")
            v = v == "1" ? "TRUE" : "FALSE";
        else if (type is "" or "n" && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
            v =
                date && d >= 1 && d < 2958466 ? DateTime.FromOADate(d).ToString(d % 1 == 0 ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
                : Math.Abs(d) < 1e15 ? Math.Round(d, 10).ToString("0.##########", CultureInfo.InvariantCulture) // 0.1 + 0.2 is saved as 0.30000000000000004
                : v;
        return v.IndexOfAny(new[] { ',', '"', '\n' }) < 0 ? v : "\"" + v.Replace("\"", "\"\"").Replace('\n', ' ') + "\"";
    }

    // Which styles of a cell show its number as a date
    static bool[] Dates(Parts parts)
    {
        var own = new HashSet<string>();
        var list = new List<bool>();
        bool inside = false;
        using var x = parts.Xml("xl/styles.xml");
        while (x != null && x.Read())
            if (x.LocalName == "cellXfs")
                inside = x.NodeType == XmlNodeType.Element && !x.IsEmptyElement;
            else if (x.NodeType != XmlNodeType.Element)
                continue;
            else if (x.LocalName == "numFmt")
            {
                string code = x.GetAttribute("formatCode") ?? "";
                code = code.Length > 255 ? "" : Regex.Replace(code, "\"[^\"]*\"|\\[[^\\]]*\\]|\\\\.", "");
                if (Regex.IsMatch(code, "[yd]", RegexOptions.IgnoreCase))
                    own.Add(x.GetAttribute("numFmtId") ?? "");
            }
            else if (inside && x.LocalName == "xf")
            {
                string id = x.GetAttribute("numFmtId") ?? "";
                list.Add(id is "14" or "15" or "16" or "17" or "22" || own.Contains(id));
            }
        return list.ToArray();
    }
}
