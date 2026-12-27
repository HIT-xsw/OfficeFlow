using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace OfficeFlow;

/// <summary>Read the original row grid, not formatted exports or stale formula caches.</summary>
public static partial class Notifications
{
    private const int MaxRows = 200_000;
    private const int MaxColumns = 16_384;
    private const int MaxCells = 4_000_000;
    private const long XmlLimit = 48L * 1024 * 1024;

    public static string[][] ReadTable(string path)
    {
        try
        {
            var rows = Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".csv" => ReadDelimited(path, ','),
                ".tsv" => ReadDelimited(path, '\t'),
                ".xlsx" => ReadSpreadsheet(path),
                _ => throw new InvalidDataException("名单请选择 UTF-8 CSV、TSV 或 XLSX 文件。")
            };
            if (rows.Count == 0) return [];
            int width = rows.Max(a => a.Length);
            CheckTableSize(rows.Count, width);
            return rows.Select(values =>
            {
                if (values.Length == width) return values;
                var result = new string[width];
                Array.Copy(values, result, values.Length);
                Array.Fill(result, "", values.Length, width - values.Length);
                return result;
            }).ToArray();
        }
        catch (DecoderFallbackException ex)
        {
            throw new InvalidDataException("名单编码无法读取，请另存为 UTF-8 CSV。", ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException or InvalidDataException or FormatException or OverflowException)
        {
            throw new InvalidDataException("读取表格失败，请检查文件格式和访问权限。" + ex.Message, ex);
        }
    }

    private static void CheckTableSize(int height, int width)
    {
        if (width > MaxColumns || height > MaxRows || (long)height * width > MaxCells)
            throw new InvalidDataException("表格过大或存在远离数据区的单元格，请删去空白尾部或分批导入。");
    }

    private static List<string[]> ReadDelimited(string path, char separator)
    {
        using var input = File.OpenRead(path);
        if (input.Length > XmlLimit) throw new InvalidDataException("名单超过单次处理上限，请拆分文件。");
        using var reader = new StreamReader(input, new UTF8Encoding(true, true), detectEncodingFromByteOrderMarks: true);
        var rows = new List<string[]>();
        var row = new List<string>();
        var field = new StringBuilder();
        bool quoted = false, closedQuote = false;

        void EndField()
        {
            CheckTableSize(rows.Count + 1, row.Count + 1);
            row.Add(field.ToString());
            field.Clear();
            closedQuote = false;
        }
        void EndRow()
        {
            EndField();
            rows.Add(row.ToArray());
            row.Clear();
        }

        while (reader.Read() is int value && value != -1)
        {
            char c = (char)value;
            if (quoted)
            {
                if (c != '"') field.Append(c);
                else if (reader.Peek() == '"') { reader.Read(); field.Append('"'); }
                else { quoted = false; closedQuote = true; }
            }
            else if (c == separator) EndField();
            else if (c == '\n' || c == '\r')
            {
                if (c == '\r' && reader.Peek() == '\n') reader.Read();
                EndRow();
            }
            else if (closedQuote)
                throw new InvalidDataException($"第 {rows.Count + 1} 条记录的引号后有多余字符。");
            else if (c == '"' && field.Length == 0) quoted = true;
            else field.Append(c);
        }
        if (quoted) throw new InvalidDataException($"第 {rows.Count + 1} 条记录的双引号未闭合。");
        if (closedQuote || field.Length != 0 || row.Count != 0) EndRow();
        return rows;
    }

    internal static XDocument ReadXml(ZipArchiveEntry? entry)
    {
        if (entry is null || entry.Length > XmlLimit)
            throw new InvalidDataException("文档的必要部件缺失或超出大小限制。");
        using var input = entry.Open();
        using var reader = XmlReader.Create(input, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = XmlLimit
        });
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }

    private static List<string[]> ReadSpreadsheet(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var book = ReadXml(zip.GetEntry("xl/workbook.xml")).Root!;
        XNamespace x = book.Name.Namespace;
        var sheet = book.Element(x + "sheets")?.Elements(x + "sheet")
            .FirstOrDefault(s => (string?)s.Attribute("state") is null or "visible")
            ?? throw new InvalidDataException("没有可见工作表。");
        var sheetId = sheet.Attributes().FirstOrDefault(a => a.Name.LocalName == "id")?.Value;
        var links = ReadXml(zip.GetEntry("xl/_rels/workbook.xml.rels"));
        var link = links.Root!.Elements().FirstOrDefault(e =>
            (string?)e.Attribute("Id") == sheetId &&
            ((string?)e.Attribute("Type"))?.EndsWith("/worksheet", StringComparison.Ordinal) == true);
        var target = (string?)link?.Attribute("Target");
        if (string.IsNullOrEmpty(target) || target.Contains("..") || (string?)link?.Attribute("TargetMode") == "External")
            throw new InvalidDataException("首个可见工作表不是可读取的本地表格。");
        string entryPath = target.StartsWith('/') ? target[1..] : "xl/" + target;
        var data = ReadXml(zip.GetEntry(entryPath)).Root!.Element(x + "sheetData");
        if (data == null) throw new InvalidDataException("未找到表格数据。");
        string Text(XElement? el) => el is null ? "" : string.Concat(el.Descendants(x + "t")
            .Where(t => t.Parent?.Name != x + "rPh").Select(t => t.Value));
        string[] strings = zip.GetEntry("xl/sharedStrings.xml") is { } shared
            ? ReadXml(shared).Root!.Elements(x + "si").Select(Text).ToArray() : [];
        var styles = zip.GetEntry("xl/styles.xml") is { } styleEntry ? ReadXml(styleEntry).Root : null;
        var formats = styles?.Element(x + "numFmts")?.Elements(x + "numFmt")
            .ToDictionary(f => (int)f.Attribute("numFmtId")!, f => (string?)f.Attribute("formatCode") ?? "") ?? [];
        int[] numberFormats = styles?.Element(x + "cellXfs")?.Elements(x + "xf")
            .Select(f => (int?)f.Attribute("numFmtId") ?? 0).ToArray() ?? [];
        bool date1904 = (string?)book.Element(x + "workbookPr")?.Attribute("date1904") is "1" or "true";

        string ReadCell(XElement c)
        {
            if (c.Element(x + "f") is { } f)
                return f.Value.Length == 0 ? "=#UNAVAILABLE!" : "=" + f.Value;
            var v = c.Element(x + "v")?.Value ?? "";
            switch ((string?)c.Attribute("t"))
            {
                case "s":
                    if (!int.TryParse(v, out int i) || i < 0 || i >= strings.Length)
                        throw new InvalidDataException("共享文本索引错误，位置 " + c.Attribute("r")?.Value);
                    return strings[i];
                case "inlineStr": return Text(c.Element(x + "is"));
                case "b": return v == "1" ? "TRUE" : "FALSE";
                case "e": return "=" + v;
                case "n" or null: break;
                default: return v;
            }
            int style = (int?)c.Attribute("s") ?? 0;
            int fmt = style >= 0 && style < numberFormats.Length ? numberFormats[style] : 0;
            string mask = formats.GetValueOrDefault(fmt, "");
            if (mask.Length is > 0 and <= 64 && mask.All(ch => ch == '0') &&
                decimal.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n >= 0 && n == decimal.Truncate(n))
                return n.ToString(mask, CultureInfo.InvariantCulture);
            if ((fmt is >= 14 and <= 22 or >= 27 and <= 36 or >= 50 and <= 58 ||
                Regex.IsMatch(mask, @"(?i)y+[年\/\-\.]+m+")) &&
                double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double serial) &&
                serial >= 0 && serial < 2_950_000)
            {
                if (fmt is >= 18 and <= 21) return DateTime.FromOADate(serial).ToString("HH:mm:ss", CultureInfo.InvariantCulture);
                if (!date1904 && serial >= 60 && serial < 61) return "1900-02-29";
                var date = DateTime.FromOADate(serial + (date1904 ? 1462 : serial < 60 ? 1 : 0));
                return date.ToString(date.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            }
            return v;
        }

        var rows = new List<string[]>();
        foreach (var row in data.Elements(x + "row"))
        {
            var cells = row.Elements(x + "c").Where(c => c.HasElements).ToList();
            if (cells.Count == 0 && row.Attribute("r") != null) continue;
            int index = (int?)row.Attribute("r") ?? rows.Count + 1;
            CheckTableSize(index, 1);
            if (index <= rows.Count) throw new InvalidDataException("工作表的行号重复或顺序异常。");
            while (rows.Count < index - 1) rows.Add([]);
            var values = new List<string>();
            foreach (var cell in cells)
            {
                var address = (string?)cell.Attribute("r");
                int col = 0;
                if (address is not null)
                {
                    foreach (char ch in address)
                    {
                        if (ch is < 'A' or > 'Z') break;
                        col = checked(col * 26 + ch - 'A' + 1);
                    }
                }
                else col = values.Count + 1;
                if (col <= values.Count) throw new InvalidDataException("工作表的单元格地址重复或顺序异常。");
                CheckTableSize(index, col);
                while (values.Count < col - 1) values.Add("");
                values.Add(ReadCell(cell));
            }
            rows.Add(values.ToArray());
        }
        return rows;
    }
}
