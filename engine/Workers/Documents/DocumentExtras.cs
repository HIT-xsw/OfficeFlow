using System.Globalization;
using System.Text.Json;

namespace OfficeFlow;

public static partial class DocumentExtras
{
    private static string Option(JsonElement a, string key, string fallback = "") =>
        a.TryGetProperty("options", out var o) && o.ValueKind == JsonValueKind.Object && o.TryGetProperty(key, out var value)
        && value.ValueKind is JsonValueKind.String or JsonValueKind.Number ? value.ToString().Trim() : fallback;

    private static string[] Inputs(JsonElement args)
    {
        if (!args.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array || files.GetArrayLength() == 0)
            throw new InvalidDataException("请先选择输入文件。");
        var paths = files.EnumerateArray().Select(x => x.GetString() ?? "").ToArray();
        if (paths.Any(p => !Path.IsPathFullyQualified(p))) throw new InvalidDataException("请重新选择本地文件。");
        return paths;
    }

    public static object Run(string action, JsonElement a, string stage)
    {
        string[] files = Inputs(a);
        Directory.CreateDirectory(stage);
        var items = new List<object>();
        int issues = 0, created = 0;
        void Record(string label, string file, string reason, bool review = false)
        {
            if (review) issues++;
            if (file.Length > 0) created++;
            items.Add(new { key = $"{items.Count + 1:D3}", label, file, reason, state = review ? "review" : "done" });
        }
        var font = Option(a, "font", "微软雅黑");
        if ((action is "wordStyle" or "pptFont") && (font.Length is 0 or > 62 || font.Any(char.IsControl)))
            throw new InvalidDataException("请填写有效的字体名称。");
        for (int index = 0; index < files.Length; index++)
        {
            Progress.Report("检查文档", index + 1, files.Length);
            string path = files[index], label = Path.GetFileName(path), stem = Path.GetFileNameWithoutExtension(path);
            if (stem.Length > 72) stem = stem[..(char.IsHighSurrogate(stem[71]) ? 71 : 72)];
            string ext = Path.GetExtension(path).ToLowerInvariant();
            string prefix = $"{index + 1:D3}_{stem}";
            string Output(string leaf) => Path.Combine(stage, leaf);
            try
            {
                string file;
                switch (action)
                {
                    case "wordCheck" or "wordStyle":
                        if (ext != ".docx") throw new InvalidDataException("请选择 DOCX 文件。");
                        if (action == "wordCheck")
                        {
                            var missing = Notifications.MissingFields(path);
                            if (missing.Count == 0) Record(label, "", "未发现未替换的双花括号或占位控件。");
                            foreach (var issue in missing) Record(label, "", issue, true);
                            break;
                        }
                        if (!decimal.TryParse(Option(a, "fontSize", "12"), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture,
                            out decimal size) || size is < 5 or > 96 || size * 2 != decimal.Truncate(size * 2))
                            throw new InvalidDataException("字号支持 5 至 96 磅，以 0.5 磅为单位。");
                        string style = Option(a, "style", "Normal");
                        file = prefix + "_样式.docx";
                        int changed = Notifications.UnifyStyle(path, Output(file), style, font, (int)(size * 2));
                        Record(label, file, $"已统一「{style}」的 {changed} 个段落为 {font}、{size} 磅，建议核对换页。");
                        break;
                    case "officeUpgrade":
                        if (ext is not (".doc" or ".xls" or ".ppt")) throw new InvalidDataException("只能转换 DOC、XLS、PPT。");
                        file = prefix + ext + "x";
                        Notifications.Upgrade(path, Output(file));
                        Record(label, file, "已用 LibreOffice 生成新版副本，请核对版式、公式和图表。");
                        break;
                    case "pdfRotate":
                        file = prefix + "_旋转.pdf";
                        Record(label, file, Rotate(path, Output(file), a));
                        break;
                    case "pptMerge":
                        label = "合并演示文稿";
                        file = "合并演示文稿.pptx";
                        int merged = PresentationPackage.Merge(files, Output(file));
                        Record(label, file, $"已按输入顺序保留 {merged} 页。请检查字体和备注。");
                        break;
                    case "pptSplit":
                        foreach (var leaf in PresentationPackage.Split(path, stage, prefix))
                            Record(label, leaf, "已保留本页及其母版、图片、备注和图表关系。");
                        break;
                    case "pptFont":
                        file = prefix + "_字体.pptx";
                        int runs = PresentationPackage.Font(path, Output(file), font);
                        Record(label, file, $"已将 {runs} 处文字或默认样式改为 {font}，请核对文字溢出和特殊符号。");
                        break;
                    case "pptImages" or "pptLong":
                        if (ext != ".pptx") throw new InvalidDataException("请选择 PPTX 文件。");
                        var images = RenderSlides(path, stage, prefix, Option(a, "engine", "builtin"), action == "pptLong");
                        foreach (string leaf in images.Files) Record(label, leaf, images.Note);
                        break;
                    default: throw new InvalidDataException("未知文档操作。");
                }
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
            {
                Record(label, "", PdfTools.Explain(ex), true);
            }
            if (action == "pptMerge") break;
        }
        return new { items, summary = $"已检查 {files.Length} 份输入，生成 {created} 份副本，{issues} 项待核对。" };
    }
}
