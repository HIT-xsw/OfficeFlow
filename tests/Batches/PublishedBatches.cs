using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using OfficeFlow;

// Run with --engine <published exe>. All requests use the same engine protocol and commit log as the UI.
internal static class PublishedBatches
{
    public static void Run(string engine, string root)
    {
        var failedRetries = new List<string>();
        var start = new ProcessStartInfo(engine)
        {
            ArgumentList = { Path.Combine(root, "journal") },
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8
        };
        using var process = Process.Start(start) ?? throw new InvalidOperationException("引擎未启动。");
        try
        {
            VerifyArchive();
            VerifyMonthly();
            if (failedRetries.Count != 0)
                throw new InvalidOperationException("重复执行产生了额外文件或改写原件：" + string.Join("；", failedRetries));
            Console.WriteLine("Published engine passed 6 phases and 6 no-op retries.");
        }
        finally
        {
            process.StandardInput.Close();
            if (!process.WaitForExit(10000)) process.Kill(true);
        }

        JsonElement Send(object request)
        {
            process.StandardInput.WriteLine(JsonSerializer.Serialize(request));
            process.StandardInput.Flush();
            var raw = process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(90)).GetAwaiter().GetResult();
            using var reply = JsonDocument.Parse(raw ?? throw new InvalidOperationException("引擎意外退出。"));
            var message = reply.RootElement;
            Require(message.GetProperty("ok").GetBoolean(), raw!);
            return message.GetProperty("result").Clone();
        }

        void Retry(string label, object request, JsonElement first, string output)
        {
            var before = Snapshot(output);
            var again = Send(request);
            var after = Snapshot(output);
            int added = again.GetProperty("added").GetInt32();
            if (added != 0 || before.Count != after.Count || before.Any(item => !after.TryGetValue(item.Key, out var stamp) || stamp != item.Value))
                failedRetries.Add($"{label} 新增 {added} 文件");
            Require(Text(again, "status") == Text(first, "status"), $"{label} 重跑状态变化");
            Require(Text(again, "summary") == Text(first, "summary"), $"{label} 重跑业务计数变化");
            Console.WriteLine($"{label} · {Text(first, "summary")} · 重跑新增 {added}");
        }

        void VerifyArchive()
        {
            string folder = Directory.CreateDirectory(Path.Combine(root, "40 人材料")).FullName;
            string output = Path.Combine(root, "归档结果");
            var ids = Enumerable.Range(1, 40).Select(i => i.ToString("D3", CultureInfo.InvariantCulture)).ToArray();
            static string Name(string id) => id is "001" or "017" ? "同名测试" : "合成人员" + id;
            var roster = Path.Combine(root, "40 人名单.csv");
            File.WriteAllLines(roster, new[] { "编号,姓名" }.Concat(ids.Select(id => $"{id},{Name(id)}")), new UTF8Encoding(true));
            void Photo(string id) => File.WriteAllBytes(Path.Combine(folder, id + "_照片.png"),
                Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="));
            foreach (var id in ids)
            {
                if (id != "017") Photo(id);
                foreach (var kind in new[] { "申请表", "证明" })
                    BatchWorkbook.Write(folder, $"{id}_{kind}.xlsx", ["编号", "用途"], [[id, kind]]);
            }
            string conflicting = $"026_{Name("026")}_申请表.xlsx";
            BatchWorkbook.Write(folder, conflicting, ["编号", "用途"], [["026", "另一份申请表"]]);
            var request = new { op = "run", action = "archive", files = new[] { roster }, folder, output, options = new { } };
            var previous = new Dictionary<string, (string Hash, DateTime Modified)>();
            for (int expected = 38; expected <= 40; expected++)
            {
                if (expected == 39) Photo("017");
                if (expected == 40) File.Move(Path.Combine(folder, conflicting), Path.Combine(root, conflicting));
                var sources = Snapshot(folder);
                var result = Send(request);
                var items = Items(result);
                var pending = items.Where(i => Text(i, "state") == "review").ToDictionary(i => Text(i, "key"));
                Require(pending.Count == 40 - expected && Text(result, "status") == (expected < 40 ? "review" : "done"), "归档状态错误");
                if (expected == 38) Require(Text(pending["017"], "reason").Contains("缺少照片"), "017 缺件原因不正确");
                if (expected < 40) Require(Text(pending["026"], "reason").Contains("申请表有 2 份"), "026 冲突未持续保留");
                var report = ReadReport(result, output, "报名核对清单");
                Require(report.Length == 41 && report.Skip(1).Count(r => r[2] == "已归档") == expected, "核对清单状态不一致");
                var now = Snapshot(output, "*.zip");
                Require(now.Count == expected && previous.All(p => now.TryGetValue(p.Key, out var state) && state == p.Value),
                    "补交不应修改已完成的 ZIP");
                foreach (var id in ids)
                {
                    var path = Path.Combine(output, $"归档-{id}_{Name(id)}.zip");
                    if (pending.ContainsKey(id)) { Require(!File.Exists(path), $"待核人员 {id} 被打包"); continue; }
                    using var zip = ZipFile.OpenRead(path);
                    Require(zip.Entries.Count == 3, $"{id} 的附件数异常");
                    foreach (var entry in zip.Entries)
                    {
                        Require(entry.FullName == entry.Name && entry.Name.StartsWith(id + "_", StringComparison.Ordinal), "同名串件或路径异常");
                        using var stream = entry.Open();
                        Require(Convert.ToHexString(SHA256.HashData(stream)) == sources[entry.Name].Hash, $"{id} 附件内容不一致");
                    }
                }
                Retry($"归档 {expected}/40", request, result, output);
                Require(Snapshot(folder).SequenceEqual(sources), "归档时源文件发生变化");
                previous = now;
            }
        }

        void VerifyMonthly()
        {
            string folder = Directory.CreateDirectory(Path.Combine(root, "8 份回件")).FullName;
            string output = Path.Combine(root, "月报结果");
            string[] files = Enumerable.Range(1, 8).Select(i => Path.Combine(folder, $"{i}部月报" + (i % 2 == 0 ? ".xlsx" : ".csv"))).ToArray();
            void Sheet(int i, bool fixedInput)
            {
                string path = files[i - 1];
                var id = (i * 2 - 1).ToString("D4", CultureInfo.InvariantCulture);
                var refund = (i * 2).ToString("D4", CultureInfo.InvariantCulture);
                int paid = i * 100;
                if (i % 2 != 0)
                {
                    File.WriteAllLines(path, ["单据编号,部门,项目,金额", $"{id},{i}部,采购,{paid}.25", $"{refund},{i}部,退款,-{i}"]);
                    return;
                }
                var rows = new List<object?[]> { new object?[] { -i, "退款", refund, $"{i}部" }, new object?[] { paid + 0.25m, "采购", id, $"{i}部" } };
                if (i == 8 && !fixedInput) rows.Add([9999, "采购", "0001", "1部"]);
                BatchWorkbook.Write(folder, Path.GetFileName(path), ["实付金额", "摘要", "编号", "单位"], rows);
                if (i == 6 && !fixedInput) AddStaleFormula(path);
            }
            for (int i = 1; i <= files.Length; i++) Sheet(i, false);
            var request = new { op = "run", action = "monthly", files, output, options = new { } };
            foreach (var (phase, correction, pending, count, net) in new[]
            {
                ("冲突与公式", 0, 3, 17, 3471.75m),
                ("只消除冲突", 8, 1, 16, 3572m),
                ("确认退款原值", 6, 0, 16, 3566m)
            })
            {
                if (correction != 0)
                {
                    var source = files[correction - 1];
                    File.Move(source, Path.Combine(root, "更正前-" + Path.GetFileName(source)));
                    Sheet(correction, true);
                }
                var sources = Snapshot(folder);
                var result = Send(request);
                var review = Items(result).Where(i => Text(i, "state") == "review").ToList();
                Require(review.Count == pending && Text(result, "status") == (pending == 0 ? "done" : "review"), $"{phase} 状态不符");
                if (pending > 0)
                {
                    Require(!Directory.EnumerateFiles(output, "月报汇总-正式*.xlsx").Any(), "未核实数据进入了正式汇总");
                    Require(review.Any(i => Text(i, "reason").Contains("A2") && Text(i, "reason").Contains("公式")), "公式来源或待核缺失");
                }
                if (correction == 0) Require(review.Count(i => Text(i, "reason").Contains("金额冲突")) == 2, "冲突的双方均应进入核对");
                var detail = ReadReport(result, output, "月报核对表");
                var summary = ReadReport(result, output, pending == 0 ? "月报汇总-正式" : "月报汇总-草稿");
                Require(detail.Length == count + 1 && detail.Skip(1).Count(r => r[5] == "待核") == pending, "核对表行数错误");
                Require(detail.Skip(1).Select(r => r[7]).Distinct().Count() == 8, "有部门回件未保留");
                Require(detail.Skip(1).Any(r => r[0] == "0016" && r[1] == "8部" && r[9] == "A2"), "重排后的来源或列映射错误");
                Require(summary.Length == 10 && Money(summary[^1][7]) == net, "草稿或正式净额错误");
                if (pending == 0)
                    Require(Money(summary[^1][5]) == 3602m && Money(summary[^1][6]) == 36m, "支出或退款错误");
                Retry("8 份月报 · " + phase, request, result, output);
                Require(Snapshot(folder).SequenceEqual(sources), "月报处理时改写了原件");
            }
        }
    }

    private static void AddStaleFormula(string file)
    {
        using var archive = ZipFile.Open(file, ZipArchiveMode.Update);
        var entry = archive.GetEntry("xl/worksheets/sheet1.xml")!;
        using var stream = entry.Open();
        var doc = XDocument.Load(stream);
        var ns = doc.Root!.Name.Namespace;
        var cell = doc.Descendants(ns + "c").Single(c => (string?)c.Attribute("r") == "A2");
        cell.ReplaceNodes(new XElement(ns + "f", "0-6"), new XElement(ns + "v", "999999"));
        stream.Position = 0;
        stream.SetLength(0);
        doc.Save(stream);
    }

    private static decimal Money(string s) => decimal.Parse(s, CultureInfo.InvariantCulture);
    private static string Text(JsonElement item, string key) => item.GetProperty(key).GetString()!;
    private static JsonElement[] Items(JsonElement result) => result.GetProperty("items").EnumerateArray().ToArray();
    private static string[][] ReadReport(JsonElement result, string output, string label)
    {
        var item = Items(result).Single(i => Text(i, "label") == label);
        return Notifications.ReadTable(Path.Combine(output, Text(item, "file")));
    }

    private static Dictionary<string, (string Hash, DateTime Modified)> Snapshot(string directory, string pattern = "*") =>
        Directory.GetFiles(directory, pattern).Order(StringComparer.Ordinal).ToDictionary(p => Path.GetFileName(p),
            p => (Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))), File.GetLastWriteTimeUtc(p)));

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
