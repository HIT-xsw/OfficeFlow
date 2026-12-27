using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OfficeFlow;

public static partial class Vision
{
    internal sealed record TextLine(int Page, string Method, string Text, string Coordinates);

    internal static IEnumerable<TextLine> Extract(string path, string language)
    {
        foreach (var page in ReadPages(path, language).Select(BuildRows))
        {
            if (page.Rows.Count == 0)
                throw new InvalidDataException($"第 {page.Number} 页未提取到发票文字。");
            foreach (var row in page.Rows)
                yield return new TextLine(page.Number, page.Method, string.Join(" ", row.Cells), string.Join(" | ", row.Locations));
        }
    }

    private static int ReviewRows(string action, JsonElement options, string path, Grid[] pages, List<object> items)
    {
        var all = options.ValueKind == JsonValueKind.Object && options.TryGetProperty("reviewRows", out var mode) && mode.GetString() == "all";
        var hash = Batches.RowId(path);
        int pending = 0;
        foreach (var page in pages)
        {
            for (var index = 0; index < page.Rows.Count; index++)
            {
                var row = page.Rows[index];
                var reversal = row.Cells.Any(text => Regex.IsMatch(text, "退款|冲销|退回|退费|refund", RegexOptions.IgnoreCase)) &&
                    row.Cells.Length > 1 && Batches.Money(row.Cells[^1]) > 0;
                if (reversal)
                {
                    row = row with { Note = "退款行金额显示为正数，请核对是否漏读负号。" + row.Note };
                    page.Rows[index] = row;
                }
                var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                    path + "\0" + page.Method + "\0" + row.Raw + "\0" + string.Join("\t", row.Cells))))[..16];
                var rowId = $"{action}:{hash}:{page.Number}:{row.Number}:{fingerprint}";
                bool edited = Batches.Correction(options, rowId, out var edits) &&
                    Enumerable.Range(1, row.Cells.Length).All(n => edits.TryGetProperty("列 " + n, out var v) &&
                        v.ValueKind == JsonValueKind.String && v.GetString()!.Trim().Length is > 0 and <= 32767);
                bool suspicious = reversal || row.Note.Contains("双读差异") || action == "pdfExcel" && row.Note.Length > 0;
                if (!edited && !all && page.Method == "文字层" && !suspicious) continue;
                var values = new Dictionary<string, string>();
                for (int i = 0; i < row.Cells.Length; i++)
                {
                    var key = "列 " + (i + 1);
                    if (edited)
                    {
                        var replacement = edits.GetProperty(key).GetString()!.Trim();
                        System.Xml.XmlConvert.VerifyXmlChars(replacement);
                        row.Cells[i] = replacement == "（空）" ? "" : replacement;
                    }
                    values[key] = row.Cells[i].Length == 0 ? "（空）" : row.Cells[i];
                }
                if (edited)
                    page.Rows[index] = row with { Verified = true, Note = "已人工核对。" + row.Note };
                else pending++;
                items.Add(new {
                    key = $"第 {page.Number} 页 · 第 {row.Number} 行", rowId, label = Path.GetFileName(path) + " · " + row.Raw,
                    state = edited ? "done" : "review", source = path, page = page.Number,
                    reason = (edited ? "已人工核对。 " : "请核对各列，留空请填“（空）”。 ") + row.Note +
                        $" 位置（左、上、宽、高 %） {string.Join(" | ", row.Locations)}",
                    values, missing = values.Keys.ToArray(), locations = row.Locations, file = ""
                });
            }
        }
        return pending;
    }

    private static BatchWorkbook.Tab Details(Grid[] pages)
    {
        // A repeated header updates the mapping, a carry-over or total never becomes a transaction.
        var candidates = new List<(Grid Page, Row Row, int Key, int Amount, bool UnclearHeader)>();
        int key = -1, amount = -1;
        bool ambiguous = false;
        foreach (var page in pages)
        {
            foreach (var row in page.Rows)
            {
                var cells = row.Cells.Select(v => v.Replace(" ", "").Trim().ToLowerInvariant()).ToArray();
                var k = Array.FindIndex(cells, t => t is "编号" or "单据编号" or "业务编号" or "流水号" or "序号" or "id" or "no.");
                var a = Array.FindIndex(cells, t => t is "金额" or "金额(元)" or "金额（元）" or "实付金额" or "报销金额" or "amount" or "cost");
                if (k >= 0 || a >= 0)
                {
                    ambiguous = false;
                    if (k < 0 && a >= 0 && page.Method != "文字层")
                    {
                        var possible = Enumerable.Range(0, cells.Length)
                            .Where(i => cells[i].Length is >= 2 and <= 5 && cells[i].EndsWith('号')).ToArray();
                        if (possible.Length == 1) { k = possible[0]; ambiguous = true; }
                    }
                    key = k;
                    amount = a;
                    continue;
                }
                if (key < 0 || amount < 0 || Math.Max(key, amount) >= cells.Length) continue;
                if (cells.Any(t => Regex.IsMatch(t, @"^(?:承前页|转下页|.*(?:小计|合计|总计|汇总|累计)|subtotal|total|carryforward)[:：]?$"))) continue;
                if (!Regex.IsMatch(cells[key], @"^[a-z0-9][a-z0-9._/-]*$") || !cells[key].Any(char.IsAsciiDigit)) continue;
                candidates.Add((page, row, key, amount, ambiguous));
            }
        }
        var repeats = candidates.GroupBy(c => c.Row.Cells[c.Key], StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var records = new List<object?[]>();
        foreach (var (page, row, id, col, unclearHeader) in candidates)
        {
            var number = row.Cells[id];
            var value = Batches.Money(row.Cells[col]);
            var state = repeats.Contains(number) ? "重复编号，未计入" : value == null ? "金额不明，未计入" :
                unclearHeader ? "请核对表头，未计入" : row.Verified ? "已核对" :
                page.Method == "文字层" && row.Note.Length == 0 ? "文字层候选" : "待核对";
            records.Add([number, string.Join(" ", row.Cells.Where((_, i) => i != id && i != col)),
                state is "已核对" or "文字层候选" ? value : null, state, page.Number, row.Number, row.Locations[id], row.Locations[col],
                row.Raw, row.Cells[col]]);
        }
        return new BatchWorkbook.Tab("明细候选",
            ["编号", "项目及其他列", "金额", "状态", "来源页", "页内行", "编号位置(%)", "金额位置(%)", "原始行", "金额读数（文本）"], records);
    }
}
