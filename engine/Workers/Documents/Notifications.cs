using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace OfficeFlow;

public static partial class Notifications
{
    private const string BodyPart = "word/document.xml";
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly Regex Field = new(@"\{\{\s*([^{}\r\n]+?)\s*\}\}", RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private static string Fetch(Dictionary<string, string> row, Match match)
    {
        var key = match.Groups[1].Value.Trim();
        if (key.Length == 0 || !row.TryGetValue(key, out string? value) || string.IsNullOrWhiteSpace(value))
            throw new InvalidDataException($"通知缺少必填内容「{key}」。");
        if (value.StartsWith('='))
            throw new InvalidDataException($"「{key}」为公式或表格错误，请先核对实际值。");
        return value;
    }

    private static void CheckTemplate(ZipArchive zip)
    {
        if (zip.Entries.Count > 2048 || zip.Entries.Sum(e => e.Length) > 96L * 1024 * 1024 ||
            zip.Entries.Select(e => e.FullName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != zip.Entries.Count)
            throw new InvalidDataException("模板部件重复、过多或太大，请先简化文档。");
        if (zip.GetEntry(BodyPart) == null)
            throw new InvalidDataException("这不是可读的 DOCX 通知模板。");
        foreach (var entry in zip.Entries)
        {
            if (entry.FullName.Contains("vbaProject", StringComparison.OrdinalIgnoreCase) ||
                entry.FullName.StartsWith("word/activeX/", StringComparison.OrdinalIgnoreCase) ||
                entry.FullName.StartsWith("word/embeddings/", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("模板含宏、控件或嵌入对象，请提供无宏的普通 DOCX。");
            if (entry.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase) &&
                ReadXml(entry).Descendants().Any(r =>
                    string.Equals((string?)r.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase) &&
                    !((string?)r.Attribute("Type") ?? "").EndsWith("/hyperlink", StringComparison.Ordinal)))
                throw new InvalidDataException("模板引用了外部文件，请将图片或内容嵌入文档。");
        }
    }

    private static bool IsPrinted(string name) => name == BodyPart ||
        (name.EndsWith(".xml", StringComparison.Ordinal) &&
         (name.StartsWith("word/header", StringComparison.Ordinal) || name.StartsWith("word/footer", StringComparison.Ordinal)));

    private static XDocument ReadPart(ZipArchiveEntry entry)
    {
        var doc = ReadXml(entry);
        if (doc.Root?.Name.Namespace != W)
            throw new InvalidDataException("当前仅支持常规 DOCX 文档，请用另存为标准 Word 文档。");
        if (doc.Descendants().Any(e => e.Name == W + "ins" || e.Name == W + "del" ||
            e.Name == W + "moveFrom" || e.Name == W + "moveTo" || e.Name == W + "commentRangeStart"))
            throw new InvalidDataException("模板存在修订或批注，请先确认修订并清除批注，以免误发。");
        var fieldCodes = string.Concat(doc.Descendants(W + "instrText").Select(node => node.Value))
            + string.Join(" ", doc.Descendants(W + "fldSimple").Select(node => (string?)node.Attribute(W + "instr")));
        if (Regex.IsMatch(fieldCodes, @"\b(DDEAUTO|DDE|INCLUDEPICTURE|INCLUDETEXT|DATABASE|LINK|MACROBUTTON)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            throw new InvalidDataException("模板含外部引用或动态命令，请先替换为固定内容。");
        return doc;
    }

    private static IEnumerable<XElement> Inline(XElement p) => p.Descendants().Where(node =>
        (node.Name == W + "t" || node.Name == W + "tab" || node.Name == W + "br" || node.Name == W + "cr") &&
        node.Ancestors(W + "p").FirstOrDefault() == p);

    private static string InlineText(XElement node) =>
        node.Name == W + "t" ? node.Value : node.Name == W + "tab" ? "\t" :
        (string?)node.Attribute(W + "type") == "page" ? "\f" : "\n";

    private static string TextOf(ZipArchive zip, out bool simplified)
    {
        simplified = false;
        var paragraphs = new List<string>();
        foreach (var entry in zip.Entries.Where(e => IsPrinted(e.FullName)).OrderBy(e =>
            e.FullName.StartsWith("word/header", StringComparison.Ordinal) ? 0 : e.FullName == BodyPart ? 1 : 2))
        {
            var doc = ReadPart(entry);
            simplified |= doc.Descendants().Any(e => e.Name == W + "drawing" || e.Name == W + "pict" ||
                e.Name == W + "tbl" || e.Name == W + "object" || e.Name == W + "instrText" || e.Name == W + "txbxContent");
            foreach (var p in doc.Descendants(W + "p"))
            {
                var s = string.Concat(Inline(p).Select(InlineText));
                if (p.Element(W + "pPr")?.Element(W + "pageBreakBefore") != null) s = "\f" + s;
                paragraphs.Add(s);
            }
        }
        return string.Join("\n", paragraphs);
    }

    public static string GetText(string docxPath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(docxPath);
            CheckTemplate(zip);
            return TextOf(zip, out _);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException or InvalidDataException)
        {
            throw new InvalidDataException("无法读取通知模板。" + ex.Message, ex);
        }
    }

    // Word may split even a single placeholder across runs. Apply matches right-to-left
    // so untouched source positions and all surrounding formatting stay valid.
    private static void FillParagraph(XElement paragraph, Dictionary<string, string> row)
    {
        var spans = new List<(int Offset, XElement Node)>();
        var full = new StringBuilder();
        foreach (var node in Inline(paragraph))
        {
            if (node.Name == W + "t" && node.Value.Length != 0) spans.Add((full.Length, node));
            full.Append(InlineText(node));
        }
        foreach (Match m in Field.Matches(full.ToString()).Cast<Match>().Reverse())
        {
            var replacement = Fetch(row, m);
            int start = spans.FindLastIndex(s => s.Offset <= m.Index);
            int last = spans.FindLastIndex(s => s.Offset < m.Index + m.Length);
            for (int i = start; i <= last; i++)
            {
                var (offset, node) = spans[i];
                string left = i == start ? node.Value[..(m.Index - offset)] : "";
                string right = i == last ? node.Value[(m.Index + m.Length - offset)..] : "";
                node.Value = left + (i == start ? replacement : "") + right;
                node.SetAttributeValue(XNamespace.Xml + "space", "preserve");
            }
        }
        foreach (var (_, node) in spans)
        {
            if (!node.Value.Contains('\n') && !node.Value.Contains('\r')) continue;
            var lines = node.Value.ReplaceLineEndings("\n").Split('\n');
            node.Value = lines[0];
            XElement cursor = node;
            foreach (var line in lines.Skip(1))
            {
                var next = new XElement(W + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), line);
                cursor.AddAfterSelf(new XElement(W + "br"), next);
                cursor = next;
            }
        }
    }

    private static void WriteNew(string path, MemoryStream content)
    {
        using var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        content.Position = 0;
        content.CopyTo(target);
    }

    public static void FillDocx(Dictionary<string, string> row, string template, string outputDocx)
    {
        try
        {
            using var source = ZipFile.OpenRead(template);
            CheckTemplate(source);
            using var result = new MemoryStream();
            using (var zip = new ZipArchive(result, ZipArchiveMode.Create, true))
            {
                foreach (var part in source.Entries)
                {
                    using var dest = zip.CreateEntry(part.FullName, CompressionLevel.Fastest).Open();
                    if (!IsPrinted(part.FullName))
                    {
                        using var stream = part.Open();
                        stream.CopyTo(dest);
                        continue;
                    }
                    var doc = ReadPart(part);
                    foreach (var p in doc.Descendants(W + "p").ToArray()) FillParagraph(p, row);
                    doc.Save(dest, SaveOptions.DisableFormatting);
                }
            }
            WriteNew(outputDocx, result);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException or InvalidDataException or ArgumentException)
        {
            throw new InvalidDataException("生成 Word 通知失败，请检查模板、目录权限及同名文件。" + ex.Message, ex);
        }
    }

    public static string Render(Dictionary<string, string> row, string template, string outputPdf, string engine)
    {
        try
        {
            bool isFile = template.EndsWith(".docx", StringComparison.OrdinalIgnoreCase) && !template.Contains('\n');
            bool simplified = false;
            string source = template;
            if (isFile)
            {
                using var input = ZipFile.OpenRead(template);
                CheckTemplate(input);
                source = TextOf(input, out simplified);
            }
            if (string.IsNullOrWhiteSpace(source)) throw new InvalidDataException("通知模板没有可用正文。");
            string text = Field.Replace(source, match => Fetch(row, match));
            if (engine != "builtin")
                return ExportNative(row, template, isFile, text, outputPdf, engine);
            using var result = new MemoryStream();
            int pages = NotificationPdf.Create(text, result);
            WriteNew(outputPdf, result);
            var warnings = new List<string>();
            if (pages > 1) warnings.Add($"通知已换页，共 {pages} 页，请确认版面。");
            if (simplified) warnings.Add("模板含表格、域或图形，内置通知仅按文字重新排版，请核对或另存原版 Word。");
            return string.Join(" ", warnings);
        }
        catch (InvalidDataException) { throw; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new InvalidDataException("生成 PDF 通知失败，请检查模板、字体及输出位置。" + ex.Message, ex);
        }
    }

    public static string CreateDemoTemplate(string dir)
    {
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "报到通知模板.docx");
        WriteTemplate(path, ["报到通知书", "编号  {{编号}}", "{{姓名}}，您好！",
            "请代表{{单位}}前往以下地点办理报到手续。", "报到地点  {{报到地点}}",
            "请携带本通知书并在报到时核对个人信息。", "如需更正信息，请提前联系会务组。", "会务组"]);
        return path;
    }

    internal static void WriteTemplate(string path, IReadOnlyList<string> lines)
    {
        using var content = new MemoryStream();
        using (var zip = new ZipArchive(content, ZipArchiveMode.Create, true))
        {
            void Write(string name, string xml)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                writer.Write(xml);
            }
            Write("[Content_Types].xml", """
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                  <Default Extension="xml" ContentType="application/xml"/>
                  <Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/>
                </Types>
                """);
            Write("_rels/.rels", """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/>
                </Relationships>
                """);
            var body = new XElement(W + "body");
            for (int i = 0; i < lines.Count; i++)
            {
                string value = lines[i];
                var paragraph = new XElement(W + "p",
                    new XElement(W + "pPr",
                        new XElement(W + "spacing", new XAttribute(W + "after", i == 0 ? "400" : "240")),
                        new XElement(W + "jc", new XAttribute(W + "val", i == 0 ? "center" : value == "会务组" || value.StartsWith("编号  ") ? "right" : "left"))));
                // Split one demo field to exercise ordinary Word run boundaries.
                string[] chunks = value.StartsWith("{{姓名}}", StringComparison.Ordinal) ? [value[..3], value[3..]] : [value];
                foreach (var chunk in chunks)
                    paragraph.Add(new XElement(W + "r", new XElement(W + "rPr",
                        new XElement(W + "rFonts", new XAttribute(W + "eastAsia", "微软雅黑")),
                        i == 0 ? new XElement(W + "b") : null,
                        new XElement(W + "sz", new XAttribute(W + "val", i == 0 ? 48 : 28))),
                        new XElement(W + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), chunk)));
                body.Add(paragraph);
            }
            body.Add(new XElement(W + "sectPr", new XElement(W + "pgSz", new XAttribute(W + "w", 11906), new XAttribute(W + "h", 16838))));
            Write(BodyPart, new XElement(W + "document", new XAttribute(XNamespace.Xmlns + "w", W), body).ToString(SaveOptions.DisableFormatting));
        }
        WriteNew(path, content);
    }
}
