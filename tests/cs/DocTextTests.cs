using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

// The text of files for the chat: real documents (tests/fixtures/documents) and hostile ones
static class DocTextTests
{
    static byte[] Zip(params (string name, string text)[] parts)
    {
        var to = new MemoryStream();
        using (var zip = new ZipArchive(to, ZipArchiveMode.Create, true))
            foreach (var (name, text) in parts)
                using (var w = new StreamWriter(zip.CreateEntry(name).Open()))
                    w.Write(text);
        return to.ToArray();
    }

    static byte[] B(string s)
    {
        return Encoding.Latin1.GetBytes(s);
    }

    static string Packed(string s)
    {
        var to = new MemoryStream();
        using (var z = new ZLibStream(to, CompressionLevel.Optimal, true))
            z.Write(B(s));
        return Encoding.Latin1.GetString(to.ToArray());
    }

    static string Pdf(string content, string font = "<</Type/Font/Subtype/Type1/BaseFont/Helvetica>>", string more = "")
    {
        return "%PDF-1.4\n1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj\n2 0 obj<</Type/Pages/Kids[3 0 R]/Count 1/Resources<</Font<</F1 5 0 R>>/XObject<</X 6 0 R>>>>>>endobj\n"
            + "3 0 obj<</Type/Page/Parent 2 0 R/Contents 4 0 R>>endobj\n4 0 obj<</Length "
            + content.Length
            + ">>stream\n"
            + content
            + "\nendstream endobj\n5 0 obj"
            + font
            + "endobj\n"
            + more
            + "\ntrailer<</Root 1 0 R>>";
    }

    static string Read(byte[] bytes, out string why, int most = 100000)
    {
        return DocText.Read("x", bytes, most, out why);
    }

    static string Read(string s)
    {
        return Read(B(s), out _) ?? "";
    }

    public static void Run(Action<string, Func<bool>> T)
    {
        string dir = AppContext.BaseDirectory;
        while (dir != null && !Directory.Exists(Path.Combine(dir, "tests", "fixtures", "documents")))
            dir = Path.GetDirectoryName(dir);
        byte[] File(string name) => System.IO.File.ReadAllBytes(Path.Combine(dir, "tests", "fixtures", "documents", name));

        foreach (string name in new[] { "letter.docx", "letter.odt", "letter.rtf", "system.pdf" })
            T(
                "document: " + name,
                () =>
                {
                    string text = Read(File(name), out string why) ?? "";
                    bool ok = why == null && text.Contains("Quarterly report\n") && text.Contains("The yearly price is 42 dollars.") && text.Contains("Müller & Söhne owe 1,200 euro.");
                    if (!ok)
                        Console.WriteLine(why + " " + text);
                    return ok;
                }
            );
        T(
            "document: a PDF of a browser, with a table, letters drawn together and other scripts",
            () =>
            {
                string text = Read(File("browser.pdf"), out string why) ?? "";
                bool ok =
                    text.StartsWith("Page 1\nInvoice 77\n")
                    && text.Contains("The yearly price is 42 dollars for Müller.")
                    && text.Contains("Office files fit flags “first”.")
                    && System.Text.RegularExpressions.Regex.IsMatch(text, "Apples +12\\s*\nPears +7")
                    && text.Contains("Page 2\nSecond page: 你好 Привет");
                if (!ok)
                    Console.WriteLine(why + " " + text);
                return ok;
            }
        );
        T(
            "pdf: lines, spaces, escapes and forms",
            () =>
                Read(Pdf("BT /F1 10 Tf 50 700 Td (One \\(two\\) \\101) Tj 0 -12 Td [(Wo)10(rd)-600(next)] TJ T* <4869> Tj ET /X Do", more: "6 0 obj<</Subtype/Form/Length 40>>stream\nBT /F1 10 Tf 50 500 Td (In a form) Tj ET\nendstream endobj"))
                == "Page 1\nOne (two) A\nWord next\nHi\n\nIn a form"
        );
        T(
            "pdf: objects that are packed, and a changed one",
            () =>
            {
                string inside = "1 0 5 32 <</Type/Catalog/Pages 2 0 R>>   <</Type/Font/Subtype/Type1>>",
                    page = Packed("BT /F1 10 Tf 50 700 Td (Packed text) Tj ET"),
                    all = Packed(inside);
                return Read(
                        "%PDF-1.7\n9 0 obj<</Type/ObjStm/N 2/First 9/Filter/FlateDecode/Length " + all.Length + ">>stream\n" + all + "\nendstream endobj\n"
                            + "2 0 obj<</Type/Pages/Kids[3 0 R]>>endobj 3 0 obj<</Type/Page/Contents 7 0 R/Resources<</Font<</F1 5 0 R>>>>>>endobj\n"
                            + "4 0 obj<</Length 1>>stream\nx\nendstream endobj 3 0 obj<</Type/Page/Contents 4 0 R/Resources<</Font<</F1 5 0 R>>>>>>endobj\n"
                            + "4 0 obj<</Filter[/FlateDecode]/Length 3>>stream\n" + page + "\nendstream endobj"
                    ) == "Page 1\nPacked text";
            }
        );
        T(
            "pdf: names of letters and a map to letters",
            () =>
                Read(Pdf("BT /F1 10 Tf (\\001\\002\\003\\004) Tj ET", "<</Subtype/Type1/Encoding<</Differences[1/Adieresis/fi/uni20AC/one]>>>>")) == "Page 1\nÄfi€1"
                && Read(Pdf("BT /F1 10 Tf <00010002> Tj ET", "<</Subtype/Type0/ToUnicode 6 0 R>>", "6 0 obj<</Length 60>>stream\n1 beginbfrange <0001> <0002> <0041> endbfrange\nendstream endobj")) == "Page 1\nAB"
        );
        T(
            "pdf: protected, without text and broken ones say so",
            () =>
            {
                Read(B("%PDF-1.4\ntrailer<</Encrypt 9 0 R>>"), out string a);
                Read(B(Pdf("0 0 m 10 10 l S")), out string b);
                Read(B("%PDF-1.4\n1 0 obj" + new string('[', 5000)), out string c);
                Read(B("%PDF-1.4"), out string d);
                return a == "locked" && b == "scan" && (c == "broken" || c == "scan") && d == "scan";
            }
        );
        T(
            "pdf: one that leads to itself ends",
            () =>
                Read("%PDF-1.4\n1 0 obj 1 0 R endobj 2 0 obj<</Type/Catalog/Pages 3 0 R>>endobj 3 0 obj<</Kids[3 0 R 3 0 R 4 0 R]>>endobj 4 0 obj<</Type/Page/Contents 1 0 R>>endobj") == ""
                && Read(Pdf("/X Do BT /F1 9 Tf (end) Tj ET", more: "6 0 obj<</Subtype/Form/Length 11>>stream\n/X Do /X Do\nendstream endobj")) == "Page 1\nend"
        );
        T(
            "pdf: hostile fonts, strings and pages end soon and stay small",
            () =>
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                string Two(string more, string map) => Pdf("BT /F1 10 Tf <0001> Tj ET", "<</Subtype/Type0/ToUnicode 6 0 R" + more + ">>", "6 0 obj<</Length 1>>stream\n" + map + "\nendstream endobj");
                long before = GC.GetTotalAllocatedBytes();
                Read(Two("/DescendantFonts[<</W[-2000000000 0 500 0 2000000000 500]>>]", ""));
                Read(Two("", string.Concat(Enumerable.Repeat("<0000><FFFF><0041>", 20000)) + " endbfrange"));
                Read(Pdf("BT /F1 10 Tf " + string.Concat(Enumerable.Repeat("(" + new string('a', 1000) + ") Tj ", 2000)) + "ET"));
                Read("%PDF-1.4\n" + string.Concat(Enumerable.Range(1, 40000).Select(i => i + " 0 obj (")));
                Read(
                    "%PDF-1.4\n1 0 obj<</Type/Page/Contents[" + string.Concat(Enumerable.Repeat("2 0 R ", 50000)) + "]>>endobj 2 0 obj<</Length 100000>>stream\n" + new string(' ', 100000) + "\nendstream endobj"
                );
                return clock.Elapsed.TotalSeconds < 40 && GC.GetTotalAllocatedBytes() - before < 4L << 30;
            }
        );
        T(
            "a text that speaks of a PDF is a text",
            () => Read("// starts with %PDF-1.4") == "// starts with %PDF-1.4"
        );
        T(
            "excel: rows as in a CSV file, with dates and empty cells",
            () =>
            {
                const string R = "xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"";
                string text = Read(
                    Zip(
                        ("xl/workbook.xml", "<workbook " + R + "><sheets><sheet name=\"Sales\" r:id=\"rId7\"/></sheets></workbook>"),
                        ("xl/_rels/workbook.xml.rels", "<Relationships><Relationship Id=\"rId7\" Target=\"worksheets/other.xml\"/></Relationships>"),
                        ("xl/sharedStrings.xml", "<sst><si><t>Name</t></si><si><r><t>Pepper, </t></r><r><t>red</t></r></si></sst>"),
                        ("xl/styles.xml", "<styleSheet><numFmts><numFmt numFmtId=\"170\" formatCode=\"dd/mm/yyyy\"/></numFmts><cellXfs><xf numFmtId=\"0\"/><xf numFmtId=\"170\"/></cellXfs></styleSheet>"),
                        (
                            "xl/worksheets/other.xml",
                            "<worksheet><sheetData><row><c r=\"A1\" t=\"s\"><v>0</v></c><c r=\"D1\" t=\"b\"><v>1</v></c></row><row><c r=\"A2\" t=\"s\"><v>1</v></c><c r=\"B2\"><f>1+1</f><v>0.30000000000000004</v></c><c r=\"C2\" s=\"1\"><v>46385</v></c><c r=\"D2\" t=\"inlineStr\"><is><t>in</t></is></c></row></sheetData></worksheet>"
                        )
                    ),
                    out string why
                );
                bool ok = text == "Sheet: Sales\nName,,,TRUE\n\"Pepper, red\",0.3,2026-12-29,in";
                if (!ok)
                    Console.WriteLine(why + " " + text);
                return ok;
            }
        );
        T(
            "word: tables, deleted text and a DTD",
            () =>
                Read(Zip(("word/document.xml", "<!DOCTYPE x [<!ENTITY a \"b\">]><w:d xmlns:w=\"w\"><w:p><w:r><w:t>Keep</w:t></w:r><w:del><w:r><w:delText>gone</w:delText></w:r></w:del></w:p><w:tbl><w:tr><w:tc><w:p><w:t>a</w:t></w:p></w:tc><w:tc><w:p><w:t>b</w:t></w:p></w:tc></w:tr></w:tbl></w:d>")), out _)
                == "Keep\na | b |"
        );
        T(
            "powerpoint and epub in their order",
            () =>
            {
                string Slide(string t) => "<p:s xmlns:p=\"p\" xmlns:a=\"a\"><a:p><a:r><a:t>" + t + "</a:t></a:r></a:p></p:s>";
                return Read(Zip(("ppt/presentation.xml", "<x/>"), ("ppt/slides/slide2.xml", Slide("two")), ("ppt/slides/slide1.xml", Slide("one"))), out _) == "Slide 1\none\n\nSlide 2\ntwo"
                    && Read(Zip(("META-INF/container.xml", "<x/>"), ("b.opf", "<x/>"), ("c10.xhtml", "<p>last</p>"), ("c2.xhtml", "<p>first</p>")), out _) == "first\n\nlast";
            }
        );
        T(
            "text: other letters are read, programs and pictures are not",
            () =>
            {
                Read(new byte[] { 0x89, 0x50, 0x4e, 0x47, 0, 1, 2 }, out string a);
                Read(Zip(("a.txt", "x")), out string b);
                Read(new byte[] { 0xd0, 0xcf, 0x11, 0xe0, 1 }, out string c);
                return a == "nottext"
                    && b == "nottext"
                    && c == "olddoc"
                    && Read(B("name;price\r\nM\u00fcller;5"), out _) == "name;price\nMüller;5"
                    && Read(new byte[] { 0xff, 0xfe, 0x41, 0, 0xe9, 0 }, out _) == "Aé"
                    && Read(Encoding.UTF8.GetBytes("a,b\n1,2"), out _) == "a,b\n1,2";
            }
        );
        T(
            "a long file is cut and says so, one that unpacks to very much is refused",
            () =>
            {
                string cut = Read(B(new string('a', 5000)), out _, 1000);
                var bomb = new MemoryStream();
                using (var zip = new ZipArchive(bomb, ZipArchiveMode.Create, true))
                using (var to = zip.CreateEntry("word/document.xml", CompressionLevel.Fastest).Open())
                    for (int i = 0; i < 70; i++)
                        to.Write(new byte[1024 * 1024]);
                Read(bomb.ToArray(), out string why);
                return cut.Length <= 1000 && cut.Contains("left out") && why == "broken";
            }
        );
        T(
            "damaged documents never end the program",
            () =>
            {
                var random = new Random(7);
                foreach (string name in new[] { "browser.pdf", "system.pdf", "letter.docx", "letter.odt", "letter.rtf" })
                    for (int i = 0; i < 40; i++)
                    {
                        byte[] bytes = File(name);
                        for (int k = 0; k < 1 + i; k++)
                            bytes[random.Next(8, bytes.Length)] = (byte)random.Next(256);
                        Read(i % 4 == 0 ? bytes.Take(random.Next(8, bytes.Length)).ToArray() : bytes, out _);
                    }
                return true;
            }
        );
    }
}
