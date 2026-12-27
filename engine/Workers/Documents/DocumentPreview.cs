using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace OfficeFlow;

public static partial class DocumentExtras
{
    private static int Rotation(JsonElement a, int fallback)
    {
        string value = Option(a, "rotation", fallback.ToString());
        return value switch
        {
            "0" when fallback == 0 => 0, "90" => 90, "180" => 180, "270" => 270,
            _ => throw new InvalidDataException("旋转角度应为顺时针 90°、180° 或 270°。")
        };
    }

    private static int[] PageList(JsonElement a, int count)
    {
        var selection = Option(a, "pages");
        return selection.Length == 0 ? Enumerable.Range(1, count).ToArray() : PdfTools.PageOrder(selection, count).ToArray();
    }

    private static int Turn(PdfPage page, int amount)
    {
        if (page.Rotate % 90 != 0) throw new InvalidDataException("原始页面方向异常，无法确认旋转角度。");
        return (page.Rotate % 360 + 360 + amount) % 360;
    }

    private static string Rotate(string path, string output, JsonElement args)
    {
        int amount = Rotation(args, 90);
        using var pdf = PdfTools.OpenPdf(path, PdfDocumentOpenMode.Modify);
        if (pdf.Internals.GetAllObjects().OfType<PdfDictionary>().Any(d => d.Elements.ContainsKey("/ByteRange")))
            throw new InvalidDataException("数字签名文件旋转后签名将失效，已跳过。");
        var pages = PageList(args, pdf.PageCount).Distinct().ToArray();
        foreach (int number in pages)
        {
            var page = pdf.Pages[number - 1];
            page.Rotate = Turn(page, amount);
        }
        int count = PdfTools.Save(pdf, output);
        return $"共 {count} 页，所选 {pages.Length} 页已顺时针旋转 {amount}°，页序保持不变。";
    }

    // Only requested pages are rasterized and returned. No local file path reaches the renderer UI.
    public static object Preview(JsonElement a)
    {
        var paths = Inputs(a);
        if (paths.Length != 1) throw new InvalidDataException("请每次预览一份 PDF。");
        bool rotating = a.TryGetProperty("action", out var action) && action.GetString() == "pdfRotate";
        int amount = Rotation(a, rotating ? 90 : 0);
        using var source = PdfTools.OpenPdf(paths[0], PdfDocumentOpenMode.Import);
        var order = PageList(a, source.PageCount);
        if (rotating) order = order.Distinct().Order().ToArray();
        int count = Math.Min(12, order.Length);
        var tmp = Directory.CreateTempSubdirectory("OfficeFlow-Pages-");
        try
        {
            var input = Path.Combine(tmp.FullName, "preview.pdf");
            var rotations = new int[count];
            using (var doc = new PdfDocument())
            {
                for (int i = 0; i < count; i++)
                {
                    var page = source.Pages[order[i] - 1];
                    rotations[i] = Turn(page, amount);
                    doc.AddPage(page).Rotate = rotations[i];
                }
                PdfTools.Save(doc, input);
            }
            Render(input, tmp.FullName, "preview", count);
            var pages = new List<object>();
            for (int i = 0; i < count; i++)
            {
                var bytes = File.ReadAllBytes(Path.Combine(tmp.FullName, $"{i + 1}.png"));
                int width = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16));
                int height = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20));
                pages.Add(new { page = order[i], width, height, rotation = rotations[i],
                    image = "data:image/png;base64," + Convert.ToBase64String(bytes) });
            }
            return new { total = source.PageCount, selected = order.Length, pages };
        }
        finally { tmp.Delete(true); }
    }

    private static (string[] Files, string Note) RenderSlides(string path, string stage, string prefix, string engine, bool stitch)
    {
        using var zip = ZipFile.OpenRead(path);
        var original = Notifications.ReadXml(zip.GetEntry("ppt/presentation.xml"));
        var count = original.Descendants().Count(x => x.Name.LocalName == "sldId");
        if (count is < 1 or > 500) throw new InvalidDataException("一次导图支持 1 至 500 页，请先拆分过大的文稿。");
        string temp = Path.Combine(stage, ".slides-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var input = Path.Combine(temp, "slides.pdf");
            var (actual, note) = Notifications.OfficeToPdf(path, input, engine);
            if (actual != count)
                throw new InvalidDataException($"原稿 {count} 页，静态导出 {actual} 页。请检查隐藏页或特殊放映设置，未生成缺页图片。");
            Progress.Report("正在导出幻灯片", 1, count);
            Render(input, temp, stitch ? "long" : "slide", count);
            var output = new List<string>();
            for (int i = 1; i <= (stitch ? 1 : count); i++)
            {
                string name = stitch ? $"{prefix}_长图.png" : $"{prefix}_第{i:D3}页.png";
                File.Move(Path.Combine(temp, $"{i}.png"), Path.Combine(stage, name), false);
                output.Add(name);
            }
            return (output.ToArray(), $"{count} 页。{note}静态图片不保留动画、音视频或交互。");
        }
        finally { Directory.Delete(temp, true); }
    }

    internal static void Render(string pdf, string folder, string task, int expected)
    {
        if (!OperatingSystem.IsWindows()) throw new InvalidDataException("当前图片渲染需要 Windows 桌面。");
        string script = Path.Combine(AppContext.BaseDirectory, "Workers", "Documents", "RenderPages.ps1");
        if (!File.Exists(script)) throw new InvalidDataException("缺少页面预览组件，请检查安装目录。");
        string shell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        var start = new ProcessStartInfo(shell)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = folder,
            RedirectStandardError = true, RedirectStandardOutput = true,
            ArgumentList = { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script,
                "-InputFile", pdf, "-OutputFolder", folder, "-Task", task, "-PageCount", expected.ToString() }
        };
        using var proc = Process.Start(start) ?? throw new InvalidDataException("无法启动本地页面渲染组件。");
        var error = proc.StandardError.ReadToEndAsync();
        proc.BeginOutputReadLine();
        var watch = Stopwatch.StartNew();
        try
        {
            while (!proc.WaitForExit(500))
            {
                Progress.Report("正在渲染页面", 1, expected);
                if (watch.Elapsed.TotalSeconds >= (task == "preview" ? 45 : 240))
                    throw new InvalidDataException("页面渲染超时，请尝试分批导出。");
            }
        }
        finally
        {
            if (!proc.HasExited) { proc.Kill(true); proc.WaitForExit(5000); }
        }
        if (proc.ExitCode != 0)
        {
            string detail = error.GetAwaiter().GetResult();
            if (detail.Contains("TOO_LONG")) throw new InvalidDataException("拼接后高度超过 30,000 像素或总像素过多，请先拆分或使用逐页图片。");
            throw new InvalidDataException("渲染页面失败，请确认文档有效且 Windows PDF 和本地脚本组件可用。");
        }
        for (int i = 1; i <= (task == "long" ? 1 : expected); i++)
        {
            var file = new FileInfo(Path.Combine(folder, $"{i}.png"));
            if (!file.Exists || file.Length < 45 || (task == "preview" && file.Length > 1_048_576))
                throw new InvalidDataException($"第 {i} 页渲染失败。");
        }
    }
}
