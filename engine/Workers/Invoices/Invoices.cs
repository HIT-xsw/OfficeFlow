using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;

namespace OfficeFlow;

public static partial class Invoices
{
    private const string No = "发票号码", Date = "开票日期", Total = "价税合计";
    private static readonly string[] Editable = [No, Date, Total];

    private sealed class Ticket(string source, string rowId)
    {
        public readonly string Source = source, RowId = rowId;
        public readonly Dictionary<string, string> Data = new();
        public readonly List<string> Problems = [];
        public readonly List<string> Evidence = [];
        public readonly HashSet<string> Ambiguous = [];
        public string Method = "", Key = "", Day = "";
        public bool Ocr, Red, Manual;
        public int Page = 1;
        public decimal? Amount;
        public string Get(string key) => Data.GetValueOrDefault(key, "");
        public void Set(string key, string? value, string origin, int page = 1)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            value = value.Trim();
            if (value.Length > 300) { Ambiguous.Add(key); return; }
            if (!Data.TryAdd(key, value) && Get(key) != value)
            {
                var same = key switch
                {
                    Total => Batches.Money(value) is decimal amount && Batches.Money(Get(key)) == amount,
                    Date => DayOf(value) != "" && DayOf(value) == DayOf(Get(key)),
                    _ => false
                };
                if (!same) Ambiguous.Add(key);
            }
            if (key == No) Page = page;
            if (Evidence.Count < 32) Evidence.Add($"{origin} · {key}={value}");
        }

        public void Verify(JsonElement options)
        {
            if (Get("代码").Length > 0 && Get(No).Length == 8) Data[No] = Get("代码") + "-" + Get(No);
            // A negative source may not become payable merely because an edited amount is positive.
            if (Batches.Money(Get(Total)) < 0) Red = true;
            if (Batches.Correction(options, RowId, out var edits) && Editable.All(k => edits.TryGetProperty(k, out var v) &&
                v.ValueKind == JsonValueKind.String && v.GetString()?.Trim().Length is > 0 and <= 100))
            {
                foreach (var key in Editable) Data[key] = XmlConvert.VerifyXmlChars(edits.GetProperty(key).GetString()!.Trim());
                Manual = true;
            }
            Key = Get(No);
            Day = DayOf(Get(Date));
            Amount = Batches.Money(Get(Total));
            if (!Regex.IsMatch(Key, @"^(?:[0-9]{20}|[0-9]{10}(?:[0-9]{2})?-[0-9]{8})$") || Key.All(c => c == '0' || c == '-'))
                Problems.Add("票号存疑。请填20位号码，旧票按10或12位代码-8位号码填写");
            if (Day == "") Problems.Add("请核对开票日期，按 YYYY-MM-DD 填写");
            if (!Amount.HasValue) Problems.Add("价税合计缺失或格式不明");
            if (Red || Amount < 0) Problems.Add("红字或负数发票，须人工核实冲销关系，未计入");
            if (Amount == 0) Problems.Add("金额为零，未计入");
            if (Ambiguous.Count > 0) Problems.Add("同一文件有多个不同的" + string.Join("、", Ambiguous) + "，请拆分或检查原件");
        }
    }

    private static string DayOf(string text)
    {
        var normalized = text.Split('T', ' ')[0].Replace("年", "-").Replace("月", "-").Replace("日", "").Replace('/', '-');
        return DateOnly.TryParseExact(normalized, ["yyyy-MM-dd", "yyyy-M-d", "yyyyMMdd"], CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var date) ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "";
    }

    public static object Run(string action, JsonElement args, string stage)
    {
        if (action != "invoice") throw new InvalidDataException("无法识别票据任务。");
        stage = Batches.CheckedPath(stage, true);
        args.TryGetProperty("options", out var options);
        var language = options.ValueKind == JsonValueKind.Object && options.TryGetProperty("language", out var lang) &&
            lang.GetString() is "en" or "zh" or "offline" ? lang.GetString()! : "auto";
        var tickets = new List<Ticket>();
        foreach (var file in args.GetProperty("files").EnumerateArray())
        {
            var path = Batches.CheckedPath(file.GetString() ?? "", false);
            var identity = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(path)))[..12];
            var ticket = new Ticket(path, $"invoice:{Batches.RowId(path)}:{identity}");
            tickets.Add(ticket);
            try
            {
                Read(path, language, ticket);
                ticket.Verify(options);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or XmlException or JsonException or
                FormatException or TimeoutException or System.ComponentModel.Win32Exception or RegexMatchTimeoutException)
            {
                ticket.Problems.Add("无法完整读取，未计入。" + ex.Message);
            }
        }
        if (tickets.Count == 0) throw new InvalidDataException("请选择发票文件。");

        var items = new List<object>();
        var ledger = new List<object?[]>();
        var trace = new List<object?[]>();
        int pending = 0, duplicates = 0;
        decimal total = 0;
        foreach (var group in tickets.GroupBy(t => t.Key.Length == 0 ? t.RowId : t.Key, StringComparer.Ordinal))
        {
            bool conflict = group.Select(t => t.Amount).Distinct().Count() > 1 || group.Select(t => t.Day).Distinct().Count() > 1 ||
                new[] { "销售方", "购买方", "销售方税号", "购买方税号" }.Any(k => group.Select(t => t.Get(k)).Where(v => v != "").Distinct().Count() > 1);
            bool invalid = group.Any(t => t.Problems.Count > 0);
            var first = group.OrderBy(t => t.Ocr && !t.Manual).ThenBy(t => !t.Method.Contains("XML")).First();
            bool uncertain = first.Ocr && !first.Manual;
            bool accepted = !conflict && !invalid && !uncertain;
            if (accepted)
            {
                total += first.Amount!.Value;
                if (total > 9999999999999.99m) throw new InvalidDataException("合计超出安全精度，请拆分批次。");
                ledger.Add([first.Key, first.Day, first.Amount, first.Get("销售方"), first.Get("购买方"),
                    group.Count(), first.Source, first.Page, first.Manual ? "人工核对" : first.Method]);
            }
            foreach (var item in group)
            {
                var state = !accepted ? "review" : first == item ? "done" : "skipped";
                if (state == "review") pending++;
                if (state == "skipped") duplicates++;
                if (conflict) item.Problems.Add("同一票号的金额、日期或购销方冲突，整组未计入");
                else if (invalid && item.Problems.Count == 0) item.Problems.Add("同号票据存在异常，整组未计入");
                if (uncertain) item.Problems.Add("扫描识别须人工核对后计入");
                var reason = state == "skipped" ? "同一发票，未重复计入" : state == "done" ? $"计入 {item.Amount:0.00} 元" :
                    string.Join("；", item.Problems);
                var values = Editable.ToDictionary(k => k, item.Get);
                var evidence = string.Join("；", item.Evidence);
                items.Add(new { key = item.Key == "" ? $"来源 {trace.Count + 1}" : item.Key, label = Path.GetFileName(item.Source),
                    state, reason, file = "", source = item.Source, page = item.Page, rowId = item.RowId,
                    missing = Editable, values, evidence });
                trace.Add([item.Key, item.Get(Date), item.Get(Total), item.Get("销售方"), item.Get("购买方"),
                    state == "review" ? "待核" : state == "skipped" ? "重复" : "计入",
                    reason, item.Source, item.Page, item.Method, item.Manual ? "是" : "否", evidence]);
            }
        }

        const string report = "发票台账.xlsx";
        BatchWorkbook.Write(stage, report, [No, Date, Total, "销售方", "购买方", "来源数", "主来源路径", "来源页", "依据"], ledger,
            new BatchWorkbook.Tab("全部来源", [No, Date, Total, "销售方", "购买方", "状态", "原因", "来源路径", "票号页", "提取方式", "人工核对", "原始证据"], trace),
            new BatchWorkbook.Tab("批次核对", ["文件数", "计入张数", "价税合计", "重复来源", "待核来源", "口径"],
                [new object?[] { tickets.Count, ledger.Count, total, duplicates, pending, "仅本批次去重，不验真，不含红字、冲突或待核来源" }]));
        items.Add(new { key = "invoice:report", kind = "report", label = "发票台账与全部来源", state = "done", file = report, reason = "" });
        return new { items, summary = $"计入 {ledger.Count} 张，合计 {total:0.00} 元。重复来源 {duplicates} 份，待核 {pending} 份。仅限本批次，未联网验真。" };
    }
}
