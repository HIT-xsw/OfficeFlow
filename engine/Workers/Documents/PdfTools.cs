using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace OfficeFlow;

public static class PdfTools
{
    public static object Run(string action, JsonElement args, string stage)
    {
        if (action is not ("pdfMerge" or "pdfSplit" or "pdfPages" or "pdfCompress" or "pdfWatermark" or "imagesPdf" or "officePdf"))
            throw new ArgumentException("未知的 PDF 操作。");
        if (!args.TryGetProperty("files", out var input) || input.ValueKind != JsonValueKind.Array || input.GetArrayLength() == 0)
            throw new ArgumentException("请先选择待处理的文件。");
        string[] files = input.EnumerateArray().Select(f => f.GetString() ?? "").ToArray();
        if (files.Any(f => !Path.IsPathFullyQualified(f))) throw new ArgumentException("请在本机重新选择输入文件。");
        string Option(string key) => args.TryGetProperty("options", out var options) && options.ValueKind == JsonValueKind.Object &&
            options.TryGetProperty(key, out var opt) && opt.ValueKind == JsonValueKind.String ? opt.GetString()?.Trim() ?? "" : "";
        string mark = Option("text");
        string selection = Option("pages");
        string engine = Option("engine");
        if (action == "pdfWatermark" && (mark.Length is 0 or > 100 || mark.Any(char.IsControl)))
            throw new ArgumentException("请填写不超过 100 个字符的单行水印文字。");
        if (action == "officePdf" && engine == "") engine = "builtin";
        if (action == "officePdf" && engine is not ("word" or "libreoffice" or "builtin"))
            throw new ArgumentException("请选择 Microsoft Office 或内置 LibreOffice。");
        Directory.CreateDirectory(stage);
        var items = new List<object>();
        int completed = 0, review = 0, pages = 0, unchanged = 0;
        void Record(string label, string file, string reason = "")
        {
            if (file == "") review++; else completed++;
            items.Add(new { key = (items.Count + 1).ToString("D3"), label, state = file != "" ? "done" : "review", reason, file });
        }

        if (action is "pdfMerge" or "imagesPdf")
        {
            string name = action == "pdfMerge" ? "合并文档.pdf" : "图片合订.pdf";
            using var result = new PdfDocument();
            string current = "";
            try
            {
                int sourceIndex = 0;
                foreach (var file in files)
                {
                    Progress.Report("合并页面", ++sourceIndex, files.Length);
                    current = Path.GetFileName(file);
                    if (action == "imagesPdf") AddImage(result, file);
                    else
                    {
                        using var source = OpenPdf(file, PdfDocumentOpenMode.Import);
                        foreach (PdfPage page in source.Pages) result.AddPage(page);
                    }
                }
                current = name;
                pages = Save(result, Path.Combine(stage, name));
                Record(name, name, $"按选择顺序合并 {files.Length} 份文件，共 {pages} 页。");
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException))
            {
                Record(current, "", $"合并中止，未生成缺页文件。{Explain(ex)}");
            }
        }
        else
        {
            for (int index = 0; index < files.Length; index++)
            {
                Progress.Report("处理文档", index + 1, files.Length);
                string path = files[index], original = Path.GetFileName(path);
                string stem = Path.GetFileNameWithoutExtension(path);
                if (stem.Length > 90) stem = stem[..(char.IsHighSurrogate(stem[89]) ? 89 : 90)];
                string prefix = $"{index + 1:D3}_{stem}";
                try
                {
                    if (action == "officePdf")
                    {
                        string name = prefix + ".pdf";
                        var (count, note) = Notifications.OfficeToPdf(path, Path.Combine(stage, name), engine);
                        pages += count;
                        Record(original, name, $"{count} 页" + (Path.GetExtension(path).Equals(".pptx", StringComparison.OrdinalIgnoreCase)
                            ? "，静态导出不保留动画。" : "。") + note);
                    }
                    else if (action == "pdfPages")
                    {
                        using var inputPdf = OpenPdf(path, PdfDocumentOpenMode.Import);
                        var order = PageOrder(selection, inputPdf.PageCount);
                        using var outputPdf = new PdfDocument();
                        foreach (int page in order) outputPdf.AddPage(inputPdf.Pages[page - 1]);
                        string name = prefix + "_选页.pdf";
                        pages += Save(outputPdf, Path.Combine(stage, name));
                        Record(original, name, $"按指定顺序提取 {order.Count} 页。");
                    }
                    else if (action == "pdfCompress")
                    {
                        using var pdf = OpenPdf(path, PdfDocumentOpenMode.Modify);
                        string name = prefix + "_压缩.pdf";
                        string destination = Path.Combine(stage, name);
                        long originalBytes = new FileInfo(path).Length;
                        CompressStreams(pdf);
                        int count = Save(pdf, destination, originalBytes);
                        if (count == 0)
                        {
                            unchanged++;
                            items.Add(new { key = (items.Count + 1).ToString("D3"), label = original,
                                state = "done", reason = "无损压缩未减小体积，已保留原件，未创建新文件。", file = "" });
                            continue;
                        }
                        pages += count;
                        long saved = originalBytes - new FileInfo(destination).Length;
                        Record(original, name, $"无损压缩 {count} 页，节省 {saved:N0} 字节。");
                    }
                    else if (action == "pdfWatermark")
                    {
                        string name = prefix + "_水印.pdf";
                        using var pdf = OpenPdf(path, PdfDocumentOpenMode.Modify);
                        int count;
                        lock (NotificationPdf.Gate)
                        {
                            foreach (PdfPage page in pdf.Pages) Watermark(page, mark);
                            count = Save(pdf, Path.Combine(stage, name));
                        }
                        pages += count;
                        Record(original, name, $"已为 {count} 页添加文字水印。");
                    }
                    else
                    {
                        using var pdf = OpenPdf(path, PdfDocumentOpenMode.Import);
                        for (int p = 0; p < pdf.PageCount; p++)
                        {
                            Progress.Report("拆分页面", p + 1, pdf.PageCount);
                            string name = $"{prefix}_第{p + 1:D3}页.pdf";
                            using var single = new PdfDocument();
                            single.AddPage(pdf.Pages[p]);
                            Save(single, Path.Combine(stage, name));
                            pages++;
                            Record($"{original} 第 {p + 1} 页", name);
                        }
                    }
                }
                catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException))
                {
                    Record(original, "", Explain(ex));
                }
            }
        }
        string skipped = unchanged == 0 ? "" : $"另有 {unchanged} 份无损压缩未减小体积，未创建新文件。";
        return new { items, summary = $"处理 {files.Length} 份输入，生成 {completed} 份 PDF，共 {pages} 页，{review} 项待核对。" + skipped };
    }

    internal static List<int> PageOrder(string selection, int count)
    {
        const int limit = 10_000;
        if (string.IsNullOrWhiteSpace(selection) || selection.Length > 64_000)
            throw new InvalidDataException("请输入页码与范围，例如 3,1,2-4。");
        int Number(string piece)
        {
            if (!int.TryParse(piece.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int n) || n < 1 || n > count)
                throw new InvalidDataException($"页码无效，当前文件共 {count} 页，请输入 1 至 {count} 的整数。");
            return n;
        }
        // Validate the entire expression before appending any page, preserving repetitions.
        var order = new List<int>();
        foreach (var token in selection.Replace('，', ',').Replace('、', ',').Split(','))
        {
            var range = token.Split('-');
            if (range.Length > 2) throw new InvalidDataException("页码范围格式错误，请使用 2-4 这样的写法。");
            var first = Number(range[0]);
            var last = range.Length == 2 ? Number(range[1]) : first;
            if (last < first) throw new InvalidDataException("页码范围须从小到大。倒序提取时请逐页列出，如 3,2,1。");
            if (last - first + 1L > limit - order.Count) throw new InvalidDataException($"单份输出不能超过 {limit} 页，请分批提取。");
            for (int n = first; n <= last; n++) order.Add(n);
        }
        return order;
    }

    private static void CompressStreams(PdfDocument document)
    {
        document.Options.CompressContentStreams = true;
        document.Options.FlateEncodeMode = PdfFlateEncodeMode.BestCompression;
        document.Options.Layout = PdfWriterLayout.Compact;
        // Compress only plain streams. Already encoded JPEGs, fonts and image samples
        // are never decoded, resampled or converted to another color space.
        foreach (var item in document.Internals.GetAllObjects().OfType<PdfDictionary>())
        {
            if (item.Elements.ContainsKey("/ByteRange"))
                throw new InvalidDataException("检测到数字签名。为避免签名失效，未创建压缩副本。");
            if (item.Stream is not { Length: >= 256 } stream || stream.IsFiltered() ||
                item.Elements.ContainsKey("/DecodeParms") || item.Elements.ContainsKey("/F") ||
                item.Elements.GetName("/Type") is "/Metadata" or "/XRef") continue;
            stream.Zip();
        }
    }

    internal static string Explain(Exception ex) => ex switch
    {
        InvalidDataException => ex.Message,
        FileNotFoundException => "找不到原文件，请重新选择。",
        IOException or UnauthorizedAccessException => "文件被占用、输出同名或目录不可写，请检查后重试。",
        _ => "文件无法处理，请确认格式正确、内容完整且未加密。" + ex.Message
    };

    internal static PdfDocument OpenPdf(string path, PdfDocumentOpenMode mode)
    {
        if (!Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("此操作仅接受 PDF 文件。");
        var pdf = PdfReader.Open(path, mode);
        if (!pdf.SecuritySettings.IsEncrypted && pdf.PageCount > 0) return pdf;
        pdf.Dispose();
        throw new InvalidDataException("PDF 已加密或没有可用页面，请提供未加密、完整的原件。");
    }

    internal static int Save(PdfDocument document, string destination, long maxExclusive = long.MaxValue)
    {
        int expected = document.PageCount;
        string temp = destination + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                document.Save(stream, false);
            if (new FileInfo(temp).Length >= maxExclusive) return 0;
            using (var check = PdfReader.Open(temp, PdfDocumentOpenMode.Import))
                if (check.PageCount != expected) throw new InvalidDataException("输出页数核对失败。");
            File.Move(temp, destination, overwrite: false);
            return expected;
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    private static void Watermark(PdfPage page, string mark)
    {
        using var canvas = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
        var face = NotificationPdf.WatermarkFont(mark, 40);
        double width = canvas.PageSize.Width, height = canvas.PageSize.Height;
        var size = Math.Min(48, 40 * Math.Min(width, height) * 0.86 / canvas.MeasureString(mark, face).Width);
        if (size < 6) throw new InvalidDataException("水印文字超出可读范围，请缩短文字或检查页面尺寸。");
        var font = NotificationPdf.WatermarkFont(mark, size);
        var brush = new XSolidBrush(XColor.FromArgb(70, 70, 86, 105));
        canvas.TranslateTransform(width / 2, height / 2);
        canvas.RotateTransform(-30);
        canvas.DrawString(mark, font, brush, 0d, 0d, XStringFormats.Center);
    }

    private static void AddImage(PdfDocument document, string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is not (".png" or ".jpg" or ".jpeg"))
            throw new InvalidDataException("图片合成支持 JPG 和 PNG。");
        using var input = File.OpenRead(path);
        if (input.Length is < 20 or > 134_217_728) throw new InvalidDataException("图片文件不完整或超过 128 MB。");
        Span<byte> prefix = stackalloc byte[24];
        input.ReadExactly(prefix);
        bool jpeg = prefix[0] == 0xff && prefix[1] == 0xd8;
        if (!jpeg && !prefix.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
            throw new InvalidDataException("图片内容与文件类型不符。");
        if (!jpeg && ((ulong)BinaryPrimitives.ReadUInt32BigEndian(prefix.Slice(16, 4)) *
            BinaryPrimitives.ReadUInt32BigEndian(prefix.Slice(20, 4))) > 60_000_000)
            throw new InvalidDataException("图片像素过多，请先缩小后合成。");
        input.Position = 0;
        int orientation = jpeg ? JpegOrientation(input) : 1;
        input.Position = 0;
        using var image = XImage.FromStream(input);
        bool swap = orientation >= 5;
        double width = swap ? image.PixelHeight : image.PixelWidth, height = swap ? image.PixelWidth : image.PixelHeight;
        var page = document.AddPage();
        page.Size = PdfSharp.PageSize.A4;
        if (width > height) page.Orientation = PdfSharp.PageOrientation.Landscape;
        using var canvas = XGraphics.FromPdfPage(page);
        var factor = Math.Min((canvas.PageSize.Width - 48) / width, (canvas.PageSize.Height - 48) / height);
        canvas.TranslateTransform(canvas.PageSize.Width / 2, canvas.PageSize.Height / 2);
        canvas.RotateTransform(orientation switch { 3 or 4 => 180, 6 or 7 => 90, 5 or 8 => -90, _ => 0 });
        if (orientation is 2 or 4 or 5 or 7) canvas.ScaleTransform(-1d, 1d);
        var w = image.PixelWidth * factor;
        var h = image.PixelHeight * factor;
        canvas.DrawImage(image, -w / 2, -h / 2, w, h);
    }

    private static int JpegOrientation(Stream input)
    {
        input.Position = 2;
        while (input.ReadByte() == 0xff)
        {
            int marker = input.ReadByte();
            if (marker is -1 or 0xda or 0xd9) break;
            int length = input.ReadByte() * 256 + input.ReadByte() - 2;
            if (length < 0 || length > input.Length - input.Position) break;
            if (marker != 0xe1 || length < 16) { input.Position += length; continue; }
            byte[] data = new byte[length];
            input.ReadExactly(data);
            if (!data.AsSpan().StartsWith("Exif\0\0"u8)) continue;
            bool little = data[6] == 'I';
            int U16(int i) => little ? BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(i)) : BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(i));
            uint offset = little ? BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(10)) : BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(10));
            if (offset > length - 8) return 1;
            int start = (int)offset + 6;
            int count = U16(start);
            for (int i = 0, at = start + 2; i < count && at + 12 <= length; i++, at += 12)
            {
                if (U16(at) != 0x112 || U16(at + 2) != 3) continue;
                int value = U16(at + 8);
                if (value is >= 1 and <= 8) return value;
            }
        }
        return 1;
    }
}
