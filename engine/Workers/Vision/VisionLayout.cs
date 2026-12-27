using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace OfficeFlow;

public static partial class Vision
{
    private sealed record Box(string Value, double X, double Y, double W, double H)
    {
        public double Center => Y + H / 2;
        public double Right => X + W;
    }
    private sealed record Row(int Number, double Top, string Raw, string[] Cells, string Note, string[] Locations, bool Verified = false);
    private sealed record Grid(int Number, string Method, List<Row> Rows);

    private static Page Combine(Page native, Page ocr)
    {
        if (native.Words.Length == 0 || native.Width <= 0 || native.Height <= 0) return ocr;
        double sx = ocr.Width / native.Width, sy = ocr.Height / native.Height;
        var existing = native.Words.Select(w => new Token(w.Text, w.X * sx, w.Y * sy, w.W * sx, w.H * sy, 0)).ToArray();
        bool OutsideLayer(Token w) => !existing.Any(e =>
            Math.Min(w.Right, e.Right) > Math.Max(w.X, e.X) && Math.Abs(w.Center - e.Center) < 0.55 * Math.Max(w.H, e.H));
        return ocr with
        {
            Words = existing.Concat(ocr.Words.Where(OutsideLayer)).ToArray(),
            Numbers = ocr.Numbers.Where(OutsideLayer).ToArray(),
            Language = "文字层+" + ocr.Language
        };
    }

    // Windows OCR often returns a whole first column, then a whole second column.
    // Use local line boxes to preserve small punctuation and cluster by physical Y before splitting columns.
    private static Grid BuildRows(Page page)
    {
        var words = page.Words.Where(w => w.Text.Trim().Length != 0 && w.W > 0 && w.H > 0).ToArray();
        if (words.Length == 0) return new Grid(page.Number, page.Language, []);
        if (words.Length > 50000) throw new InvalidDataException($"第 {page.Number} 页文字过密，请先拆分。");
        var typical = words.Select(w => w.H).OrderBy(h => h).ElementAt(words.Length / 2);
        var fragments = new List<Box>();
        foreach (var word in words.Where(w => w.Line == 0)) fragments.Add(new Box(word.Text, word.X, word.Y, word.W, word.H));
        foreach (var line in words.Where(w => w.Line != 0).GroupBy(w => w.Line))
        {
            var pieces = line.OrderBy(w => w.X).Select(w => new Box(w.Text, w.X, w.Y, w.W, w.H));
            fragments.AddRange(Cells(pieces, typical));
        }

        var bands = new List<List<Box>>();
        foreach (var frag in fragments.OrderBy(t => t.Center))
        {
            var previous = bands.LastOrDefault()?.First();
            if (previous == null || frag.Center - previous.Center > 0.52 * Math.Max(previous.H, frag.H)) bands.Add([]);
            bands[^1].Add(frag);
        }

        var lines = bands.Select(group => Cells(group.OrderBy(v => v.X), typical).ToArray()).ToList();
        var anchors = lines.Where(l => l.Length >= 2).GroupBy(l => l.Length).OrderByDescending(g => g.Count())
            .ThenByDescending(g => g.Key).FirstOrDefault()?.First();
        var rows = new List<Row>();
        foreach (var line in lines)
        {
            var values = new List<string>();
            var locations = new List<string>();
            var flags = new HashSet<string>();
            foreach (var cell in line)
            {
                if (anchors != null && line.Length < anchors.Length && line.Length > 0)
                {
                    var index = Array.FindIndex(anchors, a => Math.Abs(a.X - cell.X) < typical ||
                        Math.Abs(a.Right - cell.Right) < typical);
                    while (index > values.Count) { values.Add(""); locations.Add(""); }
                }
                var value = cell.Value;
                if (value.Any(char.IsAsciiDigit) && page.Numbers.Length != 0)
                {
                    var number = page.Numbers.FirstOrDefault(n =>
                        Math.Abs(n.Center - cell.Center) < 0.55 * cell.H && Math.Abs(n.X - cell.X) < 0.45 * cell.H &&
                        Math.Abs(n.Right - cell.Right) < 0.45 * cell.H);
                    if (number != null && number.Text != value)
                    {
                        flags.Add($"双读差异 {value} / {number.Text}，需核对符号和小数点");
                        // Only display the secondary reading when all digits agree. Keep primary text in Raw.
                        if (string.Concat(number.Text.Where(char.IsAsciiDigit)) == string.Concat(value.Where(char.IsAsciiDigit)) &&
                            Regex.IsMatch(value, @"^[一−+\-0-9.,·，。． ]+$", RegexOptions.CultureInvariant))
                            value = number.Text;
                    }
                }
                values.Add(value);
                locations.Add(FormattableString.Invariant($"{100 * cell.X / page.Width:F2},{100 * cell.Y / page.Height:F2},{100 * cell.W / page.Width:F2},{100 * cell.H / page.Height:F2}"));
            }
            if (anchors == null) flags.Add("无稳定列，按文本行保留");
            else if (line.Length != anchors.Length) flags.Add("列数不齐，核对空列和标题");
            rows.Add(new Row(rows.Count + 1, Math.Round(line.Min(c => c.Y), 1), string.Join("\t", line.Select(c => c.Value)),
                values.ToArray(), string.Join("；", flags), locations.ToArray()));
        }
        return new Grid(page.Number, page.Language, rows);
    }

    private static IEnumerable<Box> Cells(IEnumerable<Box> ordered, double typical)
    {
        Box? cell = null;
        foreach (var part in ordered)
        {
            if (cell == null) { cell = part; continue; }
            var gap = part.X - cell.Right;
            if (gap > Math.Max(typical * 0.9, Math.Max(part.H, cell.H) * 0.8))
            {
                yield return cell;
                cell = part;
                continue;
            }
            var y = Math.Min(cell.Y, part.Y);
            var space = gap > Math.Max(cell.H, part.H) * 0.15 && cell.Value[^1] < 128 && part.Value[0] < 128;
            cell = new Box(cell.Value + (space ? " " : "") + part.Value, cell.X, y,
                Math.Max(cell.Right, part.Right) - cell.X, Math.Max(cell.Y + cell.H, part.Y + part.H) - y);
        }
        if (cell != null) yield return cell;
    }

    private static void WriteExcel(string stage, string file, Grid[] pages)
    {
        var width = pages.SelectMany(p => p.Rows).Max(r => r.Cells.Length);
        if (width > 512) throw new InvalidDataException("推断列数超过 512，请使用纯文本提取。");
        string[] headings = ["来源页", "页内行", "顶部位置", "方式", "原始行", "核对提示", .. Enumerable.Range(1, width).Select(n => $"列 {n}"),
            .. Enumerable.Range(1, width).Select(n => $"列 {n} 左上宽高(%)")];
        IEnumerable<object?[]> Export()
        {
            foreach (var page in pages)
            {
                var numeric = new HashSet<int>();
                if (page.Rows.Count == 0)
                {
                    var missing = new object?[headings.Length];
                    missing[0] = page.Number;
                    missing[5] = "本页未提取到文字";
                    yield return missing;
                }
                foreach (var row in page.Rows)
                {
                    var data = new object?[headings.Length];
                    data[0] = page.Number;
                    data[1] = row.Number;
                    data[2] = Math.Round((decimal)row.Top, 1);
                    data[3] = page.Method;
                    data[4] = row.Raw;
                    data[5] = row.Note;
                    for (int i = 0; i < row.Cells.Length; i++)
                    {
                        var text = row.Cells[i];
                        data[6 + width + i] = row.Locations[i];
                        if (Regex.IsMatch(text, @"^(?:金额|费用|收入|支出|价格|单价|总价|数量|实付金额|amount|cost|price|quantity)(?:[（(]元[）)])?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                            numeric.Add(i);
                        var normalized = text.Replace('−', '-');
                        if ((numeric.Contains(i) || normalized.Contains('.')) &&
                            Regex.IsMatch(normalized, @"^[+-]?(?:0|[1-9][0-9]*|[1-9][0-9]{0,2}(?:,[0-9]{3})+)(?:\.[0-9]{1,6})?$") &&
                            normalized.Count(char.IsAsciiDigit) <= 15 &&
                            decimal.TryParse(normalized, NumberStyles.AllowLeadingSign | NumberStyles.AllowThousands | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount))
                            data[i + 6] = amount;
                        else data[i + 6] = text;
                    }
                    yield return data;
                }
            }
        }
        BatchWorkbook.Write(stage, file, headings, Export(), Details(pages));
    }
}
