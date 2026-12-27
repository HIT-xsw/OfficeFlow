using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace OfficeFlow;

public static partial class Batches
{
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    private static readonly string[] IdNames = ["单据编号", "业务编号", "报名编号", "编号", "报名号", "序号", "工号", "学号", "ID", "单号", "单据号", "流水号"];
    private sealed record Sheet(string Source, string[] Columns, string[][] Data)
    {
        public int Find(string name) => Array.FindIndex(Columns, c => Names.Equals(c, name));

        public int Column(JsonElement options, string option, string[] aliases, bool required = true)
        {
            var requested = Text(options, option);
            if (requested.Length != 0)
            {
                var index = Find(requested);
                if (index < 0) throw new InvalidDataException($"{Source} 找不到指定列“{requested}”。");
                return index;
            }
            var matches = aliases.Select(Find).Where(i => i >= 0).ToArray();
            if (matches.Length > 1)
                throw new InvalidDataException($"{Source} 包含多个可能的{aliases[0]}列，请指定列名或调整表头。");
            if (matches.Length == 1) return matches[0];
            if (required) throw new InvalidDataException($"{Source} 缺少{aliases[0]}列。可用列名有 {string.Join("、", aliases)}。");
            return -1;
        }
    }

    private static string Text(JsonElement obj, string key) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var val)
            ? val.ToString().Trim() : "";

    private static string At(string[] row, int index) => index >= 0 && index < row.Length ? row[index] ?? "" : "";
    private static string Value(string[] row, int index) => At(row, index).Trim();
    private static bool Formula(string text) => text.TrimStart().StartsWith('=');

    public static object Run(string action, JsonElement args, string stage)
    {
        var paths = args.GetProperty("files").EnumerateArray().Select(x => x.GetString() ?? "").ToArray();
        if (paths.Length == 0) throw new InvalidDataException("请先选择 CSV 或 XLSX 文件。");
        if (action == "compare" && paths.Length != 2) throw new InvalidDataException("比对需要两份表格，依次为原表和新表。");
        if (action == "archive" && paths.Length != 1) throw new InvalidDataException("报名归档仅选择一份名单，附件请另选目录。");
        stage = CheckedPath(stage, true);
        args.TryGetProperty("options", out var options);
        var sheets = paths.Select((path, i) => Read(path, i + 1)).ToArray();
        var items = new List<object>();
        var summary = action switch
        {
            "archive" => Archive(sheets[0], paths[0], CheckedPath(Text(args, "folder"), true), options, stage, items),
            "monthly" => Monthly(sheets, options, stage, items),
            "merge" => Merge(sheets, options, stage, items),
            "compare" => Compare(sheets, options, stage, items),
            "sheetCheck" => Check(sheets, options, stage, items),
            "sheetSplit" => Split(sheets, options, stage, items),
            "sheetClean" => Clean(sheets, paths, stage, items),
            _ => throw new ArgumentException($"不支持的表格任务 {action}")
        };
        return new { items, summary };
    }

    internal static string CheckedPath(string path, bool folder)
    {
        if (string.IsNullOrWhiteSpace(path) || !(folder ? Directory.Exists(path) : File.Exists(path)))
            throw new InvalidDataException(folder ? "请选择有效的文件夹。" : "找不到所选文件。");
        var full = Path.GetFullPath(path);
        for (string? part = full; part != null; part = Path.GetDirectoryName(part))
            if ((File.GetAttributes(part) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException($"不处理链接或重解析路径 {Path.GetFileName(part)}。");
        return full;
    }

    internal static string RowId(string path)
    {
        using var input = File.OpenRead(CheckedPath(path, false));
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(input))[..32];
    }

    internal static bool Correction(JsonElement options, string rowId, out JsonElement fields)
    {
        fields = default;
        return options.ValueKind == JsonValueKind.Object && options.TryGetProperty("rowEdits", out var edits) &&
            edits.ValueKind == JsonValueKind.Object && edits.TryGetProperty(rowId, out fields) &&
            fields.ValueKind == JsonValueKind.Object;
    }

    private static Sheet Read(string path, int number)
    {
        path = CheckedPath(path, false);
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is not (".xlsx" or ".csv")) throw new InvalidDataException("仅接受 .csv 和 .xlsx。");
        var source = $"{number} · {Path.GetFileName(path)}";
        var data = Notifications.ReadTable(path);
        if (data.Length == 0 || data[0].Length == 0) throw new InvalidDataException($"{source} 没有表头。");
        var columns = data[0].Select(h => h.Trim().TrimStart('\uFEFF')).ToArray();
        if (columns.Any(string.IsNullOrWhiteSpace) || columns.Distinct(Names).Count() != columns.Length)
            throw new InvalidDataException($"{source} 表头有空列或重名列，无法安全映射。");
        if (data.Any(row => row.Skip(columns.Length).Any(c => !string.IsNullOrWhiteSpace(c))))
            throw new InvalidDataException($"{source} 有数据超出表头范围，须先补全列名。");
        return new Sheet(source, columns, data);
    }

    private static IEnumerable<(string[] Row, int Line)> Selected(Sheet sheet, JsonElement options, List<object> items)
    {
        var field = "";
        var op = "";
        var expected = "";
        if (options.ValueKind == JsonValueKind.Object &&
            (options.TryGetProperty("row_filter", out var filter) || options.TryGetProperty("rowFilter", out filter)) &&
            filter.ValueKind != JsonValueKind.Null)
        {
            field = Text(filter, "field");
            if (field.Length == 0) field = Text(filter, "column");
            op = Text(filter, "operator");
            if (op.Length == 0) op = Text(filter, "op");
            expected = Text(filter, "value");
            if (field.Length == 0 || op is not ("eq" or "ne" or "empty" or "not_empty" or "notEmpty" or "contains"))
                throw new InvalidDataException("行筛选条件不完整或不受支持。");
        }
        var col = sheet.Find(field);
        if (field.Length > 0 && col < 0) throw new InvalidDataException($"{sheet.Source} 缺少筛选列“{field}”。");
        for (var i = 1; i < sheet.Data.Length; i++)
        {
            var row = sheet.Data[i];
            if (row.All(string.IsNullOrWhiteSpace)) continue;
            var v = Value(row, col);
            if (Formula(v)) throw new InvalidDataException($"{sheet.Source} 第 {i + 1} 行筛选列含未重算公式，请提供确定值。");
            var matched = op switch
            {
                "eq" => v == expected, "ne" => v != expected,
                "empty" => v.Length == 0, "not_empty" or "notEmpty" => v.Length > 0,
                "contains" => v.Contains(expected, StringComparison.Ordinal),
                _ => true
            };
            if (matched) yield return (row, i + 1);
            else items.Add(new { key = $"{sheet.Source}:{i + 1}", label = sheet.Source, state = "skipped", reason = $"第 {i + 1} 行不符合“{field}”筛选条件", file = "" });
        }
    }

    private static void Review(List<object> items, string key, string label, string reason) =>
        items.Add(new { key, label, state = "review", reason, file = "" });

    private static void Report(List<object> items, string file) =>
        items.Add(new { key = $"report:{file}", kind = "report", label = Path.GetFileNameWithoutExtension(file), state = "done", reason = "", file });
}
