using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OfficeFlow;

public static partial class Batches
{
    private sealed record LedgerLine(
        string Id, string Dept, string Project, string Original, decimal? Amount,
        string Source, int Row, string Cell, List<string> Issues);

    // Reject malformed groups such as 12,34 and amounts that Excel would silently round.
    private static readonly Regex MoneyFormat = new(
        @"^[+-]?(?:[0-9]+|[0-9]{1,3}(?:,[0-9]{3})+)(?:\.[0-9]{1,2})?$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private const decimal SafeAmount = 9_999_999_999_999.99m;
    internal static decimal? Money(string raw)
    {
        var s = raw.Trim().Replace('−', '-').Replace('，', ',');
        if (s.Length > 1 && s[0] == '(' && s[^1] == ')') s = "-" + s[1..^1].Trim();
        if (s.StartsWith('¥') || s.StartsWith('￥')) s = s[1..].TrimStart();
        return MoneyFormat.IsMatch(s) &&
               decimal.TryParse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowThousands | NumberStyles.AllowDecimalPoint,
                   CultureInfo.InvariantCulture, out var value) && Math.Abs(value) <= SafeAmount
            ? value : null;
    }

    private static string Monthly(Sheet[] sheets, JsonElement options, string stage, List<object> items)
    {
        var ledger = new List<LedgerLine>();
        foreach (var sheet in sheets)
        {
            var id = sheet.Column(options, "idColumn", IdNames);
            var amount = sheet.Column(options, "amountColumn", ["金额", "金额（元）", "金额(元)", "实付金额", "报销金额", "本月金额", "价税合计", "Amount"]);
            var dept = sheet.Column(options, "departmentColumn", ["部门", "单位", "部门名称", "填报部门", "Department"], false);
            var project = sheet.Column(options, "projectColumn", ["项目", "摘要", "事项", "用途", "费用项目", "项目名称", "Project"], false);
            var mapped = new[] { id, amount, dept, project }.Where(i => i >= 0).ToArray();
            if (mapped.Distinct().Count() != mapped.Length) throw new InvalidDataException($"{sheet.Source} 的列映射重复。");
            var hasRows = false;
            foreach (var (row, line) in Selected(sheet, options, items))
            {
                hasRows = true;
                var key = Value(row, id);
                var raw = Value(row, amount);
                var money = Money(raw);
                var issues = new List<string>();
                if (key.Length == 0) issues.Add("缺少单据编号");
                if (mapped.Any(i => Formula(At(row, i)))) issues.Add("关键列包含未重算的公式，请核对后提供确定值");
                if (dept >= 0 && Value(row, dept).Length == 0) issues.Add("部门为空");
                if (money is null && !Formula(raw)) issues.Add("金额为空、格式异常、超过两位小数或超出精度");
                if (new[] { key, Value(row, dept), Value(row, project) }.Any(IsTotal))
                    issues.Add("疑似小计或汇总行，请仅提供明细");
                ledger.Add(new LedgerLine(key, dept < 0 ? "未提供部门列" : Value(row, dept), Value(row, project), raw,
                    money, sheet.Source, line, BatchWorkbook.ColumnName(amount + 1) + line, issues));
            }
            if (!hasRows && !sheet.Data.Skip(1).Any(row => row.Any(c => !string.IsNullOrWhiteSpace(c))))
                throw new InvalidDataException($"{sheet.Source} 没有明细，请核对输入文件。");
        }
        if (ledger.Count == 0) return "筛选后没有明细，未生成汇总。";

        foreach (var group in ledger.Where(r => r.Id.Length != 0).GroupBy(r => r.Id, Names).Where(g => g.Count() > 1))
        {
            var distinct = group.Where(r => r.Amount.HasValue).Select(r => r.Amount).Distinct().Count();
            foreach (var line in group)
                line.Issues.Add(distinct > 1 ? "单据编号重复且金额冲突" : "单据编号重复，请确认保留哪一行");
        }

        foreach (var row in ledger.Where(r => r.Issues.Count != 0))
            Review(items, $"monthly:{row.Source}:{row.Row}", row.Id.Length == 0 ? "缺少编号" : row.Id,
                $"{row.Source} {row.Cell} · {string.Join("；", row.Issues)}");

        var ready = ledger.Where(r => r.Issues.Count == 0).ToList();
        var pending = ledger.Count - ready.Count;
        var status = pending > 0 ? "草稿" : "正式";
        var detail = "月报核对表.xlsx";
        BatchWorkbook.Write(stage, detail,
            ["单据编号", "部门", "项目", "原始金额", "可计入金额", "状态", "待核原因", "来源文件", "来源行", "金额单元格"],
            ledger.Select(r => new object?[] { r.Id, r.Dept, r.Project, r.Original, r.Issues.Count == 0 ? r.Amount : null,
                r.Issues.Count == 0 ? "通过" : "待核", string.Join("；", r.Issues), r.Source, r.Row, r.Cell }));
        Report(items, detail);

        var output = $"月报汇总-{status}.xlsx";
        var total = Totals("全部部门", ledger);
        var byDepartment = ledger.GroupBy(r => r.Dept, Names).Select(group => Totals(group.Key, group));
        BatchWorkbook.Write(stage, output, ["范围", "状态", "明细数", "已核数", "待核数", "支出（元）", "退款（元）", "净额（元）", "口径"],
            byDepartment.Append(total));
        Report(items, output);
        return $"{sheets.Length} 份月报 · {status}。共 {ledger.Count} 行，待核 {pending} 行。已核净额 {total[7]:0.00} 元。";

        object?[] Totals(string label, IEnumerable<LedgerLine> input)
        {
            var lines = input.ToList();
            var amounts = lines.Where(l => l.Issues.Count == 0).Select(l => l.Amount!.Value).ToArray();
            var paid = amounts.Where(v => v > 0).Sum();
            var refunds = -amounts.Where(v => v < 0).Sum();
            if (paid > SafeAmount || refunds > SafeAmount) throw new InvalidDataException("汇总金额超出 Excel 安全精度，请拆分批次。");
            return [label, status, lines.Count, amounts.Length, lines.Count - amounts.Length, paid, refunds, paid - refunds,
                pending > 0 ? "仅汇总已核明细，待核行暂未计入" : "全部已核明细"];
        }
    }

    private static bool IsTotal(string v) => v.Replace(" ", "").TrimEnd('：', ':') is
        "合计" or "小计" or "本页小计" or "汇总" or "总计" or "本月合计" or "承前页" or "累计";
}
