using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace OfficeFlow;

public static partial class Notifications
{
    internal static List<string> MissingFields(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        CheckTemplate(zip);
        var result = new List<string>();
        foreach (var part in zip.Entries.Where(e => IsPrinted(e.FullName)))
        {
            var doc = ReadPart(part);
            string section = part.FullName == BodyPart ? "正文" : part.FullName.StartsWith("word/header") ? "页眉" : "页脚";
            int n = 0;
            foreach (var p in doc.Descendants(W + "p"))
            {
                n++;
                string value = string.Concat(Inline(p).Select(InlineText));
                var notes = Field.Matches(value).Select(m => m.Value).Distinct().ToList();
                string rest = Field.Replace(value, "");
                if (rest.Contains("{{") || rest.Contains("}}")) notes.Add("括号不完整或字段为空");
                if (p.Descendants(W + "showingPlcHdr").Any() || p.Ancestors(W + "sdt")
                    .Any(s => s.Element(W + "sdtPr")?.Element(W + "showingPlcHdr") != null))
                    notes.Add("内容控件未填");
                if (notes.Count == 0) continue;
                var cell = p.Ancestors(W + "tc").FirstOrDefault();
                string location = cell == null ? "" :
                    $" · 表格第 {(cell.Parent?.ElementsBeforeSelf(W + "tr").Count() ?? 0) + 1} 行第 {cell.ElementsBeforeSelf(W + "tc").Count() + 1} 格";
                result.Add($"{section}（{Path.GetFileName(part.FullName)}）第 {n} 段{location} · {string.Join("、", notes)}");
            }
        }
        return result;
    }

    internal static int UnifyStyle(string path, string destination, string style, string font, int halfPoints)
    {
        using var zip = ZipFile.OpenRead(path);
        CheckTemplate(zip);
        if (string.IsNullOrWhiteSpace(style)) throw new InvalidDataException("请填写段落样式名称或样式 ID。");
        var styles = zip.GetEntry("word/styles.xml") is { } part
            ? ReadXml(part).Root!.Elements(W + "style").Where(x => (string?)x.Attribute(W + "type") == "paragraph").ToArray()
            : [];
        string defaultId = (string?)styles.FirstOrDefault(x => (string?)x.Attribute(W + "default") is "1" or "true")
            ?.Attribute(W + "styleId") ?? "Normal";
        bool Equal(string? s) => string.Equals(s, style, StringComparison.OrdinalIgnoreCase);
        var wanted = styles.Where(s => Equal((string?)s.Attribute(W + "styleId")) ||
            Equal((string?)s.Element(W + "name")?.Attribute(W + "val"))).Select(s => (string?)s.Attribute(W + "styleId"))
            .Where(s => s != null).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (wanted.Length > 1) throw new InvalidDataException("多个段落样式匹配，请输入唯一的样式 ID。");
        var id = wanted.FirstOrDefault() ?? (Equal("Normal") || Equal("正文") ? defaultId : style);
        if (wanted.Length == 0 && Regex.Match(style, @"^标题\s*([1-9])$") is { Success: true } m)
            id = (string?)styles.FirstOrDefault(s => string.Equals((string?)s.Element(W + "name")?.Attribute(W + "val"),
                "heading " + m.Groups[1].Value, StringComparison.OrdinalIgnoreCase))?.Attribute(W + "styleId") ?? "Heading" + m.Groups[1].Value;
        int count = 0;
        using var result = new MemoryStream();
        using (var output = new ZipArchive(result, ZipArchiveMode.Create, true))
        {
            foreach (var e in zip.Entries)
            {
                using var writer = output.CreateEntry(e.FullName).Open();
                if (!IsPrinted(e.FullName))
                {
                    using var data = e.Open();
                    data.CopyTo(writer);
                    continue;
                }
                var doc = ReadPart(e);
                foreach (var p in doc.Descendants(W + "p"))
                {
                    string actual = (string?)p.Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val") ?? defaultId;
                    if (!string.Equals(actual, id, StringComparison.OrdinalIgnoreCase)) continue;
                    var runs = p.Descendants(W + "r").Where(r => r.Ancestors(W + "p").First() == p && r.Elements(W + "t").Any()).ToArray();
                    if (runs.Length == 0) continue;
                    foreach (var run in runs)
                    {
                        if (run.Element(W + "rPr") == null) run.AddFirst(new XElement(W + "rPr"));
                        SetRunFont(run.Element(W + "rPr")!, font, halfPoints);
                    }
                    count++;
                }
                doc.Save(writer, SaveOptions.DisableFormatting);
            }
        }
        if (count == 0) throw new InvalidDataException($"未匹配到「{style}」样式的文字段落，请检查名称或样式 ID。");
        WriteNew(destination, result);
        return count;
    }

    private static void SetRunFont(XElement pr, string font, int halfPoints)
    {
        var fonts = pr.Element(W + "rFonts");
        if (fonts == null)
        {
            fonts = new XElement(W + "rFonts");
            if (pr.Element(W + "rStyle") is { } style) style.AddAfterSelf(fonts);
            else pr.AddFirst(fonts);
        }
        foreach (var attr in fonts.Attributes().Where(a => a.Name.LocalName.EndsWith("theme", StringComparison.OrdinalIgnoreCase)).ToArray())
            attr.Remove();
        foreach (string slot in new[] { "ascii", "hAnsi", "eastAsia", "cs" }) fonts.SetAttributeValue(W + slot, font);
        pr.Elements(W + "sz").Remove();
        pr.Elements(W + "szCs").Remove();
        var sizes = new[] { "sz", "szCs" }.Select(n => new XElement(W + n, new XAttribute(W + "val", halfPoints)));
        var next = pr.Elements().FirstOrDefault(e => e.Name.LocalName is "highlight" or "u" or "effect" or "bdr" or "shd" or "fitText" or
            "vertAlign" or "rtl" or "cs" or "em" or "lang" or "eastAsianLayout" or "specVanish" or "oMath" or "rPrChange");
        if (next == null) pr.Add(sizes);
        else next.AddBeforeSelf(sizes);
    }
}
