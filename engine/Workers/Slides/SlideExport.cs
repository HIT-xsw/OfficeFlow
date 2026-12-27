using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;

namespace OfficeFlow;

/// <summary>One raster image per slide. No imported PDF actions, attachments or executable content.</summary>
public static partial class SlideExport
{
    private sealed record PageImage(string Path, int Width, int Height);

    public static object Run(string action, JsonElement args, string stage)
    {
        if (action != "pdfPpt") throw new InvalidDataException("未知的幻灯片任务。");
        if (!args.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array ||
            files.GetArrayLength() == 0)
            throw new InvalidDataException("请选择至少一份 PDF。");
        if (!Directory.Exists(stage)) throw new DirectoryNotFoundException("找不到临时输出目录。");

        var items = new List<object>();
        int done = 0, totalPages = 0;
        foreach (var input in files.EnumerateArray())
        {
            var key = $"pdfPpt:{items.Count + 1}";
            string source = input.ValueKind == JsonValueKind.String ? input.GetString() ?? "" : "";
            string label = Path.GetFileName(source);
            try
            {
                if (!Path.GetExtension(source).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("请选择 PDF 文件。");
                var stem = Path.GetFileNameWithoutExtension(source);
                if (string.IsNullOrWhiteSpace(stem)) throw new InvalidDataException("请先为 PDF 设置有效的文件名。");
                string file = stem + ".pptx";
                for (int n = 2; Path.Exists(Path.Combine(stage, file)); n++)
                    file = $"{stem} ({n}).pptx";
                int count = ConvertFile(source, stage, file);
                items.Add(new { key, label, state = "done", reason = $"{count} 页图片式幻灯片，页内文字不可编辑", file });
                done++;
                totalPages += count;
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException
                or JsonException or FormatException or ArgumentException or TimeoutException or System.ComponentModel.Win32Exception)
            {
                items.Add(new { key, label, state = "review", reason = ex.Message, file = "" });
            }
        }
        return new { items, summary = $"生成 {done} 份图片式 PPTX，共 {totalPages} 页，{items.Count - done} 份待核对。页内文字不可编辑。" };
    }

    private static int ConvertFile(string source, string stage, string file)
    {
        // Windows may report successful pages before a later failure. Never publish
        // a partial deck. Keep the PNGs outside the job's automatically committed tree.
        var temp = Directory.CreateTempSubdirectory("OfficeFlow-Slides-");
        string partial = Path.Combine(stage, $".slides-{Guid.NewGuid():N}.tmp");
        bool ownPartial = false;
        try
        {
            int count;
            try
            {
                var request = JsonSerializer.SerializeToElement(new { files = new[] { source } });
                var rendered = JsonSerializer.SerializeToElement(Vision.Run("pdfImages", request, temp.FullName));
                var pages = new List<PageImage>();
                foreach (var item in rendered.GetProperty("items").EnumerateArray())
                {
                    if (item.GetProperty("state").GetString() != "done")
                        throw new InvalidDataException(item.GetProperty("reason").GetString() ?? "页面渲染失败。");
                    var leaf = item.GetProperty("file").GetString() ?? "";
                    if (leaf != Path.GetFileName(leaf) || !leaf.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("页面渲染返回的文件名异常。");
                    pages.Add(ReadPage(Path.Combine(temp.FullName, leaf)));
                }
                count = pages.Count;
                if (count == 0) throw new InvalidDataException("没有可以生成幻灯片的页面。");

                using var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                ownPartial = true;
                using var zip = new ZipArchive(output, ZipArchiveMode.Create);
                WriteDeck(zip, pages);
            }
            finally { temp.Delete(recursive: true); }
            // Same-directory move only after all XML and images have been closed.
            File.Move(partial, Path.Combine(stage, file));
            ownPartial = false;
            return count;
        }
        finally
        {
            if (ownPartial)
            {
                try { File.Delete(partial); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // A staged .tmp must never be committed by the outer batch.
                    throw new InvalidOperationException("未能清理临时幻灯片，已停止本批输出。", ex);
                }
            }
        }
    }

    private static PageImage ReadPage(string path)
    {
        using var stream = File.OpenRead(path);
        Span<byte> header = stackalloc byte[24];
        Span<byte> trailer = stackalloc byte[12];
        if (stream.Length < 45) throw new InvalidDataException("渲染出的图片不完整。");
        stream.ReadExactly(header);
        stream.Seek(-12, SeekOrigin.End);
        stream.ReadExactly(trailer);
        int width = BinaryPrimitives.ReadInt32BigEndian(header[16..20]);
        int height = BinaryPrimitives.ReadInt32BigEndian(header[20..24]);
        if (!header[..8].SequenceEqual(new byte[] {137,80,78,71,13,10,26,10}) ||
            !header[12..16].SequenceEqual("IHDR"u8) || !trailer[4..8].SequenceEqual("IEND"u8)
            || width <= 0 || height <= 0)
            throw new InvalidDataException("无法读取渲染页面的尺寸或文件不完整。");
        return new PageImage(path, width, height);
    }
}
