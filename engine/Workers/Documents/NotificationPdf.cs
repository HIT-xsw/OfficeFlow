using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;

namespace OfficeFlow;

/// <summary>Offline A4 layout for text notifications; no Office process or machine font installation.</summary>
internal static class NotificationPdf
{
    internal static readonly object Gate = new();
    private const string FontFamily = "OfficeFlowChinese";
    private const double Margin = 66, LineHeight = 27, ParagraphGap = 12;

    private sealed class ChineseResolver : IFontResolver
    {
        private readonly byte[] _bytes;
        public ChineseResolver()
        {
            var fonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            string? font = new[]
            {
                Path.Combine(AppContext.BaseDirectory, "fonts", "NotoSansSC-Regular.ttf"),
                string.IsNullOrEmpty(fonts) ? null : Path.Combine(fonts, "Deng.ttf"),
                string.IsNullOrEmpty(fonts) ? null : Path.Combine(fonts, "simhei.ttf"),
                string.IsNullOrEmpty(fonts) ? null : Path.Combine(fonts, "simkai.ttf"),
                "/usr/share/fonts/truetype/wqy/wqy-zenhei.ttf"
            }.FirstOrDefault(File.Exists);
            if (font is null) throw new InvalidDataException("缺少中文字体。请使用含中文字体的组件包，或在系统中启用等线、黑体等中文字体。");
            _bytes = File.ReadAllBytes(font);
        }
        public FontResolverInfo? ResolveTypeface(string familyName, bool isBold, bool isItalic) =>
            familyName.Equals(FontFamily, StringComparison.OrdinalIgnoreCase)
                ? new FontResolverInfo(FontFamily, isBold, isItalic) : null;
        public byte[]? GetFont(string faceName) => faceName == FontFamily ? _bytes : null;
    }

    internal static int Create(string text, Stream output)
    {
        if (text.Length > 100_000) throw new InvalidDataException("通知文字过长，请缩短模板或改用文档导出。");
        lock (Gate)
        {
            GlobalFontSettings.FontResolver ??= new ChineseResolver();
            return Draw(text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "    "), output);
        }
    }

    internal static XFont WatermarkFont(string value, double size)
    {
        GlobalFontSettings.FontResolver ??= new ChineseResolver();
        var font = new XFont(FontFamily, size, XFontStyleEx.Regular, new XPdfFontOptions(PdfFontEncoding.Unicode));
        foreach (var rune in value.EnumerateRunes())
            if (GlyphHelper.GlyphIndexFromCodePoint(rune.Value, font) == 0)
                throw new InvalidDataException($"中文字体不支持水印字符「{rune}」。");
        return font;
    }

    private static int Draw(string text, Stream output)
    {
        var options = new XPdfFontOptions(PdfFontEncoding.Unicode);
        var body = new XFont(FontFamily, 14, XFontStyleEx.Regular, options);
        var title = new XFont(FontFamily, 24, XFontStyleEx.Bold, options);
        var label = new XFont(FontFamily, 11, XFontStyleEx.Regular, options);
        var seen = new HashSet<int>();
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value is '\n' or '\f' || !seen.Add(rune.Value)) continue;
            if (GlyphHelper.GlyphIndexFromCodePoint(rune.Value, body) == 0)
                throw new InvalidDataException($"本机中文字体不支持「{rune}」，请改用带有所需字符的字体并核对通知。");
        }

        using var document = new PdfDocument();
        var ink = new XSolidBrush(XColor.FromArgb(25, 44, 60));
        var subdued = new XSolidBrush(XColor.FromArgb(73, 95, 108));
        var accent = new XSolidBrush(XColor.FromArgb(10, 93, 100));
        var border = new XPen(XColor.FromArgb(178, 202, 206), 0.8);
        XGraphics? canvas = null;
        double y = 0, width = 0, bottom = 0;
        void NewPage()
        {
            canvas?.Dispose();
            if (document.PageCount >= 100) throw new InvalidDataException("通知超过 100 页，请检查名单和模板。");
            var page = document.AddPage();
            page.Size = PdfSharp.PageSize.A4;
            width = page.Width.Point - 2 * Margin;
            bottom = page.Height.Point - 85;
            y = 94;
            canvas = XGraphics.FromPdfPage(page);
            canvas.DrawLine(new XPen(accent.Color, 2), Margin, 58, Margin + 34, 58);
            canvas.DrawLine(border, Margin + 40, 58, Margin + width, 58);
            canvas.DrawLine(border, Margin, bottom + 25, Margin + width, bottom + 25);
            canvas.DrawString(document.PageCount.ToString(CultureInfo.InvariantCulture), label, subdued,
                Margin + width, bottom + 46, XStringFormats.BaseLineRight);
        }

        try
        {
            NewPage();
            bool first = true;
            // A title is optional. Avoid treating a short one-line message as a heading.
            var blocks = text.Split('\f');
            for (int b = 0; b < blocks.Length; b++)
            {
                if (b > 0) NewPage();
                var paragraphs = blocks[b].Split('\n');
                foreach (string paragraph in paragraphs)
                {
                    if (string.IsNullOrWhiteSpace(paragraph)) { y += 14; continue; }
                    bool heading = first && paragraphs.Length > 1 && paragraph.Trim().Length <= 18 &&
                        !paragraph.EndsWith('！') && !paragraph.EndsWith('。');
                    bool code = paragraph.StartsWith("编号  ", StringComparison.Ordinal);
                    bool location = paragraph.StartsWith("报到地点  ", StringComparison.Ordinal);
                    bool signature = paragraph == "会务组";
                    if (signature) y += 30;
                    if (heading) y += 22;
                    if (location) y += 10;
                    var font = heading ? title : code ? label : body;
                    var color = heading || location ? accent : code ? subdued : ink;
                    var align = heading ? XStringFormats.BaseLineCenter :
                        code || signature ? XStringFormats.BaseLineRight : XStringFormats.BaseLineLeft;
                    var x = heading ? Margin + width / 2 : code || signature ? Margin + width : Margin;
                    int at = 0;
                    while (at < paragraph.Length)
                    {
                        if (y > bottom) NewPage();
                        int length = Fit(canvas!, font, paragraph, at, width);
                        canvas!.DrawString(paragraph.Substring(at, length), font, color, x, y, align);
                        y += heading ? 38 : LineHeight;
                        at += length;
                    }
                    y += code || location ? ParagraphGap + 12 : ParagraphGap;
                    first = false;
                }
            }
        }
        finally { canvas?.Dispose(); }
        int count = document.PageCount;
        document.Save(output, false);
        return count;
    }

    private static int Fit(XGraphics canvas, XFont font, string line, int at, double width)
    {
        // A bounded prefix avoids repeated measurement of entire long fields.
        int high = Math.Min(line.Length - at, 180), low = 0;
        while (low < high)
        {
            int mid = (low + high + 1) / 2;
            int size = mid;
            if (char.IsHighSurrogate(line[at + mid - 1]) && at + mid < line.Length) size++;
            if (canvas.MeasureString(line.Substring(at, size), font).Width <= width) low = mid;
            else high = mid - 1;
        }
        int cut = Math.Max(1, low);
        if (cut + at < line.Length && char.IsHighSurrogate(line[at + cut - 1])) cut++;
        if (at + cut < line.Length && cut > 2 &&
            ("，。；：、？！）》】”’".Contains(line[at + cut]) || "（《【“‘".Contains(line[at + cut - 1])))
        {
            cut--;
            if (char.IsHighSurrogate(line[at + cut - 1])) cut--;
        }
        return cut;
    }
}
