using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace OfficeFlow;

public static partial class Vision
{
    // Leave all text editable, including adjacent rows that align as a simple table.
    private static void WriteWord(string path, Grid[] pages)
    {
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create, false, Encoding.UTF8);
        BatchWorkbook.Part(zip, "[Content_Types].xml", """
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
              <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
              <Default Extension="xml" ContentType="application/xml"/>
              <Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/>
            </Types>
            """);
        BatchWorkbook.Part(zip, "_rels/.rels", """
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/>
            </Relationships>
            """);
        using var entry = BatchWorkbook.NewEntry(zip, "word/document.xml");
        using var xml = XmlWriter.Create(entry, new XmlWriterSettings { Encoding = new UTF8Encoding(false) });
        xml.WriteStartElement("w", "document", w.NamespaceName);
        xml.WriteStartElement("w", "body", w.NamespaceName);
        foreach (var page in pages)
        {
            if (page.Number != 1)
                new XElement(w + "p", new XElement(w + "r", new XElement(w + "br", new XAttribute(w + "type", "page")))).WriteTo(xml);
            if (page.Rows.Count == 0) Paragraph("【本页未提取到文字】").WriteTo(xml);
            for (int start = 0; start < page.Rows.Count;)
            {
                var first = page.Rows[start];
                var cols = first.Cells.Length;
                int end = start + 1;
                if (cols is > 1 and <= 32)
                    while (end < page.Rows.Count && page.Rows[end].Cells.Length == cols) end++;
                if (end == start + 1)
                {
                    Paragraph(string.Join("\t", first.Cells)).WriteTo(xml);
                }
                else
                {
                    var width = 9400 / cols;
                    var borders = new[] { "top", "left", "bottom", "right", "insideH", "insideV" };
                    xml.WriteStartElement("w", "tbl", w.NamespaceName);
                    new XElement(w + "tblPr", new XElement(w + "tblW", new XAttribute(w + "w", 9400), new XAttribute(w + "type", "dxa")),
                        new XElement(w + "tblBorders", borders.Select(b => new XElement(w + b,
                            new XAttribute(w + "val", "single"), new XAttribute(w + "sz", 4), new XAttribute(w + "color", "BCC8D3"))))).WriteTo(xml);
                    new XElement(w + "tblGrid", Enumerable.Range(0, cols).Select(c =>
                        new XElement(w + "gridCol", new XAttribute(w + "w", width)))).WriteTo(xml);
                    for (var i = start; i < end; i++)
                    {
                        var cells = page.Rows[i].Cells;
                        new XElement(w + "tr", cells.Select(c => new XElement(w + "tc",
                            new XElement(w + "tcPr", new XElement(w + "tcW", new XAttribute(w + "w", width), new XAttribute(w + "type", "dxa"))),
                            Paragraph(c)))).WriteTo(xml);
                    }
                    xml.WriteEndElement();
                }
                start = end;
            }
        }
        new XElement(w + "sectPr",
            new XElement(w + "pgSz", new XAttribute(w + "w", 11906), new XAttribute(w + "h", 16838)),
            new XElement(w + "pgMar", new XAttribute(w + "top", 900), new XAttribute(w + "bottom", 900),
                new XAttribute(w + "left", 1200), new XAttribute(w + "right", 1200),
                new XAttribute(w + "header", 450), new XAttribute(w + "footer", 450), new XAttribute(w + "gutter", 0))).WriteTo(xml);
        xml.WriteEndElement();
        xml.WriteEndElement();

        XElement Paragraph(string text)
        {
            var run = new XElement(w + "r", new XElement(w + "rPr",
                new XElement(w + "rFonts", new XAttribute(w + "eastAsia", "微软雅黑")), new XElement(w + "sz", new XAttribute(w + "val", 21))));
            foreach (var part in text.Split('\t'))
            {
                if (run.Elements(w + "t").Any()) run.Add(new XElement(w + "tab"));
                run.Add(new XElement(w + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), part));
            }
            return new XElement(w + "p", new XElement(w + "pPr", new XElement(w + "spacing", new XAttribute(w + "after", 60))), run);
        }
    }
}
