using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace OfficeFlow;

public static partial class Vision
{
    private sealed record Token(string Text, double X, double Y, double W, double H, int Line)
    {
        public double Right => X + W;
        public double Center => Y + H / 2;
    }
    private sealed record Page(int Number, double Width, double Height, string Language, Token[] Words, Token[] Numbers);

    public static object Run(string action, JsonElement args, string stage)
    {
        if (action is not ("ocr" or "pdfImages" or "pdfWord" or "pdfExcel"))
            throw new InvalidDataException("未知图文转换任务。");
        stage = Batches.CheckedPath(stage, true);
        string language = "auto";
        if (args.TryGetProperty("options", out var opts) && opts.ValueKind == JsonValueKind.Object &&
            opts.TryGetProperty("language", out var lang) && lang.GetString() is "en" or "zh" or "offline") language = lang.GetString()!;
        var files = args.GetProperty("files").EnumerateArray().Select(f => f.GetString() ?? "").ToArray();
        if (files.Length == 0) throw new InvalidDataException("请选择 PDF、PNG 或 JPG。");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var items = new List<object>();
        int outputs = 0, reviews = 0;

        for (int i = 0; i < files.Length; i++)
        {
            var label = Path.GetFileName(files[i]);
            var key = $"vision:{i + 1}";
            try
            {
                var path = Batches.CheckedPath(files[i], false);
                var ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext is not (".pdf" or ".jpg" or ".jpeg" or ".png" or ".bmp") || (action != "ocr" && ext != ".pdf"))
                    throw new InvalidDataException(action == "ocr" ? "支持 PDF、JPG、PNG、BMP。" : "此转换仅接受 PDF。");
                var stem = Path.GetFileNameWithoutExtension(path);
                var title = stem;
                for (int n = 2; !names.Add(title); n++) title = $"{stem} ({n})";
                if (action == "pdfImages")
                {
                    int count = 0;
                    InvokeWindows(path, true, language, [], raw =>
                    {
                        var colon = raw.IndexOf(':');
                        if (colon < 1 || !int.TryParse(raw[..colon], out int number) || number != count + 1)
                            throw new InvalidDataException("页面顺序异常，请检查 PDF。");
                        var buffer = Convert.FromBase64String(raw[(colon + 1)..]);
                        if (buffer.Length < 8 || buffer[0] != 137 || buffer[1] != 80)
                            throw new InvalidDataException("Windows 未能生成有效 PNG。");
                        var file = $"{title}-第{number:D3}页.png";
                        using (var output = new FileStream(Path.Combine(stage, file), FileMode.CreateNew)) output.Write(buffer);
                        items.Add(new { key = $"{key}:{number}", label = $"{label} 第 {number} 页", state = "done", reason = "", file });
                        count++;
                        outputs++;
                    });
                    if (count == 0) throw new InvalidDataException("没有可渲染页面。");
                    continue;
                }

                var pages = ReadPages(path, language);
                var data = pages.Select(BuildRows).ToArray();
                if (data.All(p => p.Rows.Count == 0))
                    throw new InvalidDataException("未识别到文字，请检查清晰度、方向和系统 OCR 语言。");
                var rowItems = new List<object>();
                var pending = ReviewRows(action, opts, path, data, rowItems);
                string result;
                switch (action)
                {
                    case "pdfExcel":
                        result = title + "-表格待核.xlsx";
                        WriteExcel(stage, result, data);
                        break;
                    case "pdfWord":
                        result = title + "-可编辑.docx";
                        WriteWord(Path.Combine(stage, result), data);
                        break;
                    default:
                        result = title + "-提取.txt";
                        using (var writer = new StreamWriter(new FileStream(Path.Combine(stage, result), FileMode.CreateNew), new UTF8Encoding(true)))
                        {
                            foreach (var page in data)
                            {
                                if (data.Length > 1) writer.WriteLine($"【第 {page.Number} 页】");
                                if (page.Rows.Count == 0) writer.WriteLine("【本页未识别到文字】");
                                foreach (var row in page.Rows) writer.WriteLine(string.Join("\t", row.Cells));
                            }
                        }
                        break;
                }
                var ocr = data.Where(p => p.Method != "文字层").ToArray();
                var warnings = new List<string>();
                if (ocr.Length > 0)
                    warnings.Add($"第 {string.Join("、", ocr.Select(p => p.Number))} 页使用本机 OCR（{string.Join("、", ocr.Select(p => p.Method).Distinct())}），请核对文字、编号和金额");
                var conflicts = data.SelectMany(page => page.Rows.Where(row => row.Note.Contains("双读差异"))
                    .Select(row => $"第{page.Number}页第{row.Number}行 {row.Note}")).ToList();
                if (conflicts.Count > 0)
                    warnings.Add($"有 {conflicts.Count} 行双读不一致。" + string.Join("；", conflicts.Take(3)));
                if (data.Any(p => p.Rows.Count == 0)) warnings.Add("部分页面未识别到文字");
                if (action == "pdfExcel") warnings.Add("首表供核对。请在“明细候选”表检查跨页和小计，待核金额以文本保留，请核准后再汇总");
                if (action == "pdfWord") warnings.Add("正文可编辑，阅读顺序和排版需对照原页");
                var state = (action == "pdfExcel" && rowItems.Count == 0) || data.Any(p => p.Rows.Count == 0) ? "review" : "done";
                items.Add(new { key, label, kind = "report", state, source = path, reason = string.Join("；", warnings), file = result });
                items.AddRange(rowItems);
                reviews += pending;
                if (state == "review") reviews++;
                outputs++;
            }
            catch (Exception ex) when (ex is InvalidDataException or JsonException or FormatException or TimeoutException or System.ComponentModel.Win32Exception)
            {
                items.Add(new { key, label, state = "review", reason = ex.Message, file = "" });
                reviews++;
            }
        }
        return new { items, summary = $"处理 {files.Length} 份输入，生成 {outputs} 份文件，{reviews} 项待核对。" };
    }

    private static Page[] ReadPages(string path, string language)
    {
        var layers = new Dictionary<int, Page>();
        var scan = new List<int>();
        if (string.Equals(Path.GetExtension(path), ".pdf", StringComparison.OrdinalIgnoreCase))
            ReadTextLayers(path, layers, scan);
        if (layers.Count == 0 || scan.Count > 0)
        {
            var recognized = new Dictionary<int, Page>();
            void Recognize(string engine)
            {
                recognized.Clear();
                InvokeWindows(path, false, engine, scan, raw =>
                {
                    var page = JsonSerializer.Deserialize<Page>(raw) ?? throw new InvalidDataException("OCR 未返回页面。");
                    if (page.Number < 1 || page.Width <= 0 || page.Height <= 0 || page.Words == null || page.Numbers == null ||
                        !recognized.TryAdd(page.Number, page) || scan.Count > 0 && !scan.Contains(page.Number))
                        throw new InvalidDataException("OCR 返回的页面、尺寸或字段异常。");
                });
                if (recognized.Count == 0 || scan.Any(n => !recognized.ContainsKey(n)))
                    throw new InvalidDataException("OCR 遗漏页面，请拆分后重试。");
            }
            try { Recognize(language); }
            catch (Exception e) when (language != "offline" && File.Exists(Script(true)) &&
                e is InvalidDataException or JsonException or TimeoutException)
            {
                try { Recognize("offline"); }
                catch (Exception fallback) when (fallback is InvalidDataException or JsonException or TimeoutException)
                {
                    throw new InvalidDataException(e.Message + " 本地备用引擎也未完成。" + fallback.Message);
                }
            }
            foreach (var (n, page) in recognized)
                layers[n] = layers.TryGetValue(n, out var native) ? Combine(native, page) : page;
        }
        if (layers.Count == 0 || scan.Any(n => !layers.ContainsKey(n)) || layers.Keys.Max() != layers.Count)
            throw new InvalidDataException("有页面未能读取，请检查源 PDF。");
        return layers.Values.OrderBy(p => p.Number).ToArray();
    }

    private static string Script(bool offline) =>
        Path.Combine(AppContext.BaseDirectory, "Workers", "Vision", offline ? "OfflineVision.ps1" : "WinVision.ps1");

    private static void InvokeWindows(string path, bool png, string language, List<int> pages, Action<string> receive)
    {
        var script = Script(!png && language == "offline");
        if (!File.Exists(script)) throw new InvalidDataException("缺少本地 " + Path.GetFileName(script) + " 组件。");
        var program = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        var start = new ProcessStartInfo(program)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetDirectoryName(script)!
        };
        foreach (var arg in new[] { "-NoProfile", "-NoLogo", "-NonInteractive", "-File", script,
            "-InputFile", path, "-Task", png ? "png" : "ocr", "-Language", png ? "auto" : language }) start.ArgumentList.Add(arg);
        if (pages.Count > 0) { start.ArgumentList.Add("-Pages"); start.ArgumentList.Add(string.Join(",", pages)); }
        using var process = Process.Start(start) ?? throw new InvalidDataException("无法启动 Windows 离线识别。");
        var error = process.StandardError.ReadToEndAsync();
        try
        {
            while (true)
            {
                var line = process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(100)).GetAwaiter().GetResult();
                if (line == null) break;
                if (line.Length > 0) receive(line);
            }
            if (!process.WaitForExit(10000)) throw new TimeoutException();
            var message = error.GetAwaiter().GetResult();
            if (process.ExitCode != 0)
            {
                if (language == "offline" && message.Contains("OCR_LANGUAGE_UNAVAILABLE"))
                    throw new InvalidDataException("未启用本地 Tesseract 组件，请在组件管理中导入或下载中文与英文识别包，或切换为自动模式。");
                if (message.Contains("OCR_LANGUAGE_UNAVAILABLE"))
                    throw new InvalidDataException("未找到可用的 Windows 文字识别语言，请检查系统的中文或英文 OCR 组件。");
                if (message.Contains("TOO_MANY_PAGES")) throw new InvalidDataException("单次最多处理 500 页，请先拆分。");
                throw new InvalidDataException("本机转换未完成，请检查文件是否加密、WinRT 组件和脚本运行权限。" +
                    message.Trim()[..Math.Min(200, message.Trim().Length)]);
            }
        }
        catch (TimeoutException) { throw new TimeoutException("单页转换超时，请检查源文件或拆分后重试。"); }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(true);
                process.WaitForExit(5000);
            }
        }
    }
}
