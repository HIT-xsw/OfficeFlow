using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;

namespace OfficeFlow;

// Small XLSX writer for data-only exports. Input text is always inline text, never a formula.
internal static class BatchWorkbook
{
    private const string Ss = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string Pkg = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly UTF8Encoding Utf8 = new(false);

    // Stable metadata allows the executor to reuse identical ZIPs and reports on a retry.
    internal static Stream NewEntry(ZipArchive zip, string name)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Fastest);
        entry.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
        return entry.Open();
    }

    internal static void Part(ZipArchive zip, string name, string xml)
    {
        using var writer = new StreamWriter(NewEntry(zip, name), Utf8);
        writer.Write(xml);
    }

    internal sealed record Tab(string Name, string[] Columns, IEnumerable<object?[]> Rows);

    internal static void Write(string stage, string file, string[] columns, IEnumerable<object?[]> rows, params Tab[] extra)
    {
        Tab[] tabs = [new Tab("数据", columns, rows), .. extra];
        var overrides = string.Concat(tabs.Select((_, i) => $"""<Override PartName="/xl/worksheets/sheet{i+1}.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>"""));
        var sheets = string.Concat(tabs.Select((tab, i) => $"""<sheet name="{System.Security.SecurityElement.Escape(tab.Name)}" sheetId="{i+1}" r:id="rId{i+1}"/>"""));
        var links = string.Concat(tabs.Select((_, i) => $"""<Relationship Id="rId{i+1}" Type="{Rel}/worksheet" Target="worksheets/sheet{i+1}.xml"/>"""));
        using var output = new FileStream(Path.Combine(stage, file), FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, false, Utf8);
        Part(zip, "[Content_Types].xml", $"""
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
              <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
              <Default Extension="xml" ContentType="application/xml"/>
              <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
              {overrides}
            </Types>
            """);
        Part(zip, "_rels/.rels", $"""<Relationships xmlns="{Pkg}"><Relationship Id="rId1" Type="{Rel}/officeDocument" Target="xl/workbook.xml"/></Relationships>""");
        Part(zip, "xl/workbook.xml", $"""<workbook xmlns="{Ss}" xmlns:r="{Rel}"><sheets>{sheets}</sheets></workbook>""");
        Part(zip, "xl/_rels/workbook.xml.rels", $"""<Relationships xmlns="{Pkg}">{links}</Relationships>""");
        for (int i = 0; i < tabs.Length; i++) WriteSheet(zip, i + 1, tabs[i].Columns, tabs[i].Rows);
    }

    private static void WriteSheet(ZipArchive zip, int number, string[] columns, IEnumerable<object?[]> rows)
    {
        if (columns.Length is < 1 or > 16384) throw new InvalidDataException("导出列数超出工作表范围。");
        using var sheet = NewEntry(zip, $"xl/worksheets/sheet{number}.xml");
        using var xml = XmlWriter.Create(sheet, new XmlWriterSettings { Encoding = Utf8, NewLineHandling = NewLineHandling.Entitize });
        xml.WriteStartElement("worksheet", Ss);
        xml.WriteRaw("""<sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews>""");
        xml.WriteRaw($"""<cols><col min="1" max="{columns.Length}" width="23" customWidth="1"/></cols>""");
        xml.WriteStartElement("sheetData", Ss);
        var letters = Enumerable.Range(1, columns.Length).Select(ColumnName).ToArray();
        var line = 0;
        WriteRow(columns);
        foreach (var row in rows) WriteRow(row);
        xml.WriteEndElement();
        xml.WriteRaw($"""<autoFilter ref="A1:{letters[^1]}{line}"/>""");
        xml.WriteEndElement();

        void WriteRow(object?[] values)
        {
            if (++line > 1_048_576 || values.Length != columns.Length)
                throw new InvalidDataException("结果超出 Excel 行数限制或列数不一致，请拆分批次。");
            xml.WriteStartElement("row", Ss);
            xml.WriteAttributeString("r", line.ToString(CultureInfo.InvariantCulture));
            for (var i = 0; i < values.Length; i++)
            {
                var value = values[i];
                if (value == null) continue;
                xml.WriteStartElement("c", Ss);
                xml.WriteAttributeString("r", letters[i] + line);
                if (value is decimal or int)
                    xml.WriteElementString("v", Ss, Convert.ToString(value, CultureInfo.InvariantCulture));
                else
                {
                    var text = value.ToString() ?? "";
                    if (text.Length > 32767) throw new InvalidDataException($"单元格 {letters[i]}{line} 超过 Excel 字数限制。");
                    xml.WriteAttributeString("t", "inlineStr");
                    xml.WriteStartElement("is", Ss);
                    xml.WriteStartElement("t", Ss);
                    xml.WriteAttributeString("xml", "space", "http://www.w3.org/XML/1998/namespace", "preserve");
                    xml.WriteString(text);
                    xml.WriteEndElement();
                    xml.WriteEndElement();
                }
                xml.WriteEndElement();
            }
            xml.WriteEndElement();
        }
    }

    internal static string ColumnName(int n)
    {
        var letters = "";
        for (; n > 0; n = (n - 1) / 26)
            letters = (char)('A' + (n - 1) % 26) + letters;
        return letters;
    }
}
