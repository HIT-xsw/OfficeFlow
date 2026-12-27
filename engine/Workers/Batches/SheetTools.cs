using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace OfficeFlow;

public static partial class Batches
{
    private static string Check(Sheet[] sheets, JsonElement options, string stage, List<object> items)
    {
        var required = Text(options, "requiredColumns").Split([',', '，', '、', ';', '；'],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(Names).ToArray();
        var records = new List<(string Id, string Source, int Line, List<string> Issues)>();
        foreach (var sheet in sheets)
        {
            var id = sheet.Column(options, "idColumn", IdNames);
            var fields = required.Length > 0 ? required : sheet.Columns;
            var columns = fields.Select(h => (Name: h, Index: sheet.Find(h))).ToArray();
            foreach (var missing in columns.Where(c => c.Index < 0))
                Review(items, $"column:{sheet.Source}:{missing.Name}", sheet.Source, $"缺少列“{missing.Name}”");
            foreach (var (row, line) in Selected(sheet, options, items))
            {
                var key = Value(row, id);
                var issues = new List<string>();
                if (key.Length == 0) issues.Add("缺少主键");
                if (Formula(key)) issues.Add("主键是公式");
                foreach (var (field, column) in columns.Where(c => c.Index != id))
                {
                    var value = Value(row, column);
                    if (value.Length == 0) issues.Add("缺少" + field);
                    else if (Formula(value)) issues.Add(field + " 含公式，未重算");
                }
                records.Add((key, sheet.Source, line, issues));
            }
        }
        int groups = 0, pending = 0;
        foreach (var group in records.Where(r => r.Id.Length > 0 && !Formula(r.Id)).GroupBy(r => r.Id, Names).Where(g => g.Count() > 1))
        {
            groups++;
            foreach (var row in group) row.Issues.Add($"重复主键，第 {groups} 组（共 {group.Count()} 行）");
        }
        var result = new List<object?[]>();
        foreach (var (key, source, line, issues) in records)
        {
            var reason = string.Join("；", issues);
            result.Add([key, issues.Count == 0 ? "通过" : "待核", reason, source, line]);
            if (issues.Count > 0) Review(items, $"row:{++pending}", $"{source} 第 {line} 行 · {key}", reason);
        }
        const string report = "查漏查重清单.xlsx";
        BatchWorkbook.Write(stage, report, ["主键", "结果", "核对原因", "来源文件", "来源行"], result);
        Report(items, report);
        return $"共查 {records.Count} 行，发现 {groups} 组重复主键，待核 {pending} 行。空白整行未计入。";
    }

    private static string Split(Sheet[] sheets, JsonElement options, string stage, List<object> items)
    {
        var field = Text(options, "groupColumn");
        int size = 500, count = 0, written = 0, pending = 0;
        if (field.Length == 0 && Text(options, "rowsPerFile").Length != 0 &&
            (!int.TryParse(Text(options, "rowsPerFile"), out size) || size is < 1 or > 200000))
            throw new InvalidDataException("每份行数应为 1 到 200000 之间的整数。");
        foreach (var sheet in sheets)
        {
            var col = sheet.Find(field);
            if (field.Length > 0 && col < 0) throw new InvalidDataException($"{sheet.Source} 没有“{field}”列。");
            var selected = new List<(string Key, string[] Row)>();
            foreach (var (row, line) in Selected(sheet, options, items))
            {
                var key = col < 0 ? $"第{selected.Count / size + 1}份" : Value(row, col);
                if (key.Length == 0 || Formula(key))
                {
                    Review(items, $"split:{++pending}", $"{sheet.Source} 第 {line} 行", "分组列为空或为公式，已隔离，未拆出");
                    continue;
                }
                selected.Add((key, row));
            }
            foreach (var group in selected.GroupBy(r => r.Key, StringComparer.Ordinal))
            {
                if (++count > 2000) throw new InvalidDataException("拆分后超过 2000 份，请增加每份行数或按其他列拆分。");
                var slug = string.Concat(group.Key.EnumerateRunes().Take(40).Select(r =>
                    r.IsBmp && Path.GetInvalidFileNameChars().Contains((char)r.Value) ? "_" : r.ToString()));
                var file = $"拆分-{count:D4}-{slug}.xlsx";
                var formulas = group.Any(r => r.Row.Any(Formula));
                BatchWorkbook.Write(stage, file, sheet.Columns, group.Select(r => r.Row));
                written += group.Count();
                items.Add(new { key = $"file:{count}", label = sheet.Source + " · " + group.Key,
                    state = formulas ? "review" : "done", file,
                    reason = $"{group.Count()} 行" + (formulas ? "，原公式按文本保留，未重算" : "") });
            }
        }
        return $"生成 {count} 份表格，共 {written} 行，{pending} 行未分组。拆分副本为文本数据表。";
    }

    private static string Clean(Sheet[] sheets, string[] paths, string stage, List<object> items)
    {
        int blanks = 0, trims = 0;
        for (int i = 0; i < sheets.Length; i++)
        {
            var sheet = sheets[i];
            var file = $"清理-{i + 1:D3}-{Path.GetFileNameWithoutExtension(paths[i])}.xlsx";
            int removed = 0, changed = 0;
            var warnings = new List<string>();
            if (Path.GetExtension(paths[i]).Equals(".xlsx", StringComparison.OrdinalIgnoreCase))
                CleanWorkbook(paths[i], Path.Combine(stage, file), sheet, warnings, out changed, out removed);
            else
            {
                string Strip(string text)
                {
                    if (Formula(text)) return text;
                    var clean = text.Trim();
                    if (clean != text) changed++;
                    return clean;
                }
                var values = sheet.Data.Skip(1).Where(row => !row.All(string.IsNullOrWhiteSpace)).ToArray();
                removed = sheet.Data.Length - 1 - values.Length;
                if (values.Any(r => r.Any(Formula))) warnings.Add("CSV 中疑似公式按文本保存");
                BatchWorkbook.Write(stage, file, sheet.Columns, values.Select(row => row.Select(Strip).ToArray()));
            }
            trims += changed;
            blanks += removed;
            items.Add(new { key = $"clean:{i + 1}", label = sheet.Source, source = paths[i], file,
                state = warnings.Count > 0 ? "review" : "done",
                reason = $"修剪 {changed} 格，移除 {removed} 个空行。" + string.Join("；", warnings) });
        }
        return $"生成 {sheets.Length} 份清理副本，修剪 {trims} 格，移除 {blanks} 个空行。原件未改动。";
    }

    // Only renumber rows in a visibly simple one-sheet workbook. Otherwise preserve references and all formula XML.
    private static void CleanWorkbook(string path, string output, Sheet sheet, List<string> warnings,
        out int changed, out int removed)
    {
        changed = removed = 0;
        using var input = ZipFile.OpenRead(CheckedPath(path, false));
        if (input.Entries.Count > 4096 || input.Entries.Sum(e => e.Length) > 256L * 1024 * 1024 ||
            input.Entries.Any(e => e.FullName.Contains("vbaProject", StringComparison.OrdinalIgnoreCase) ||
                e.FullName.StartsWith("_xmlsignatures/", StringComparison.OrdinalIgnoreCase)) ||
            input.Entries.Select(e => e.FullName).Distinct(Names).Count() != input.Entries.Count)
            throw new InvalidDataException("不清理过大的工作簿、含宏、签名或重复部件的文件。");
        var book = Notifications.ReadXml(input.GetEntry("xl/workbook.xml")).Root!;
        var ns = book.Name.Namespace;
        var tabs = book.Element(ns + "sheets")!.Elements(ns + "sheet").ToArray();
        var first = tabs.First(s => (string?)s.Attribute("state") is null or "visible");
        var id = first.Attributes().First(a => a.Name.LocalName == "id").Value;
        var link = Notifications.ReadXml(input.GetEntry("xl/_rels/workbook.xml.rels")).Root!.Elements()
            .Single(e => (string?)e.Attribute("Id") == id);
        var target = link.Attribute("Target")!.Value;
        var part = target.StartsWith('/') ? target[1..] : "xl/" + target;
        var doc = Notifications.ReadXml(input.GetEntry(part));
        var root = doc.Root!;
        var data = root.Element(ns + "sheetData")!;
        if (root.Element(ns + "sheetProtection") != null)
            throw new InvalidDataException("首张可见工作表受保护，未改动。");
        string?[] shared = input.GetEntry("xl/sharedStrings.xml") is { } xml
            ? Notifications.ReadXml(xml).Root!.Elements(ns + "si").Select(si => si.Element(ns + "t")?.Value).ToArray() : [];
        bool formulas = data.Descendants(ns + "f").Any();
        bool simple = !formulas && tabs.Length == 1 && !book.Descendants(ns + "definedName").Any() &&
            !input.Entries.Any(e => e.FullName.StartsWith("xl/worksheets/_rels/", StringComparison.OrdinalIgnoreCase)) &&
            root.Elements().All(e => e.Name.LocalName is "sheetData" or "sheetViews" or "sheetFormatPr" or "cols" or
                "dimension" or "pageMargins" or "sheetPr" or "autoFilter") &&
            root.Element(ns + "autoFilter")?.HasElements != true &&
            data.Elements(ns + "row").All(r => r.Attribute("r") != null && r.Elements(ns + "c").All(c => c.Attribute("r") != null));
        int preserved = 0;
        foreach (var row in data.Elements(ns + "row").ToArray())
        {
            foreach (var c in row.Elements(ns + "c"))
            {
                if (c.Element(ns + "f") != null) continue;
                string? text = (string?)c.Attribute("t") switch
                {
                    "inlineStr" => c.Element(ns + "is")?.Element(ns + "t")?.Value,
                    "s" when int.TryParse(c.Element(ns + "v")?.Value, out var index) && index >= 0 && index < shared.Length => shared[index],
                    _ => null
                };
                if (text == null || text.Trim() == text || Formula(text)) continue;
                c.SetAttributeValue("t", "inlineStr");
                c.Element(ns + "v")?.Remove();
                c.Element(ns + "is")?.Remove();
                c.AddFirst(new XElement(ns + "is", new XElement(ns + "t", text.Trim())));
                changed++;
            }
            if (!simple) continue;
            int pos = (int)row.Attribute("r")!;
            if (pos > 1 && pos <= sheet.Data.Length && sheet.Data[pos - 1].All(string.IsNullOrWhiteSpace))
            {
                row.Remove();
                continue;
            }
            row.SetAttributeValue("r", ++preserved);
            foreach (var c in row.Elements(ns + "c"))
                c.SetAttributeValue("r", new string(c.Attribute("r")!.Value.TakeWhile(char.IsAsciiLetter).ToArray()) + preserved);
        }
        if (simple)
        {
            removed = Math.Max(0, sheet.Data.Length - preserved);
            foreach (var range in root.Elements().Where(e => e.Name.LocalName is "dimension" or "autoFilter"))
                if (removed > 0) range.SetAttributeValue("ref", $"A1:{BatchWorkbook.ColumnName(sheet.Columns.Length)}{preserved}");
        }
        else if (sheet.Data.Skip(1).Any(row => row.All(string.IsNullOrWhiteSpace)))
            warnings.Add("为保护引用、样式或关联部件，保留空行原位置");
        if (formulas) warnings.Add("保留公式及原缓存，缓存可能过期，请打开副本重算后核对");
        if (tabs.Length > 1) warnings.Add("仅清理首张可见工作表，其他表保留");
        using var stream = new FileStream(output, FileMode.CreateNew);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
        foreach (var entry in input.Entries)
        {
            using var dest = BatchWorkbook.NewEntry(zip, entry.FullName);
            if (entry.FullName == part) doc.Save(dest, SaveOptions.DisableFormatting);
            else { using var source = entry.Open(); source.CopyTo(dest); }
        }
    }
}
