using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace OfficeFlow;

public static partial class Invoices
{
    private const int MaxXml = 8 * 1024 * 1024;

    private static void Read(string path, string language, Ticket ticket)
    {
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".xml":
                using (var source = File.OpenRead(path))
                {
                    ticket.Method = "XML";
                    Structured(Parse(source), ticket, "XML");
                }
                break;
            case ".ofd":
                ReadOfd(path, ticket);
                break;
            case ".pdf": case ".jpg": case ".jpeg": case ".png": case ".bmp":
                var lines = Vision.Extract(path, language).ToArray();
                ticket.Method = string.Join("、", lines.Select(l => l.Method).Distinct());
                ticket.Ocr = lines.Any(l => l.Method != "文字层");
                foreach (var line in lines)
                    Printed(line.Text, ticket, $"第{line.Page}页 ({line.Coordinates[..Math.Min(line.Coordinates.Length, 160)]}%)", line.Page);
                break;
            default: throw new InvalidDataException("支持 XML、OFD、PDF、JPG、PNG、BMP。");
        }
    }

    private static XDocument Parse(Stream input)
    {
        using var parser = XmlReader.Create(input, new XmlReaderSettings {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxXml,
            IgnoreComments = true, IgnoreProcessingInstructions = true
        });
        return XDocument.Load(parser, LoadOptions.None);
    }

    private static void Structured(XDocument document, Ticket ticket, string origin)
    {
        foreach (var el in document.Descendants().Where(e => !e.HasElements))
        {
            var tag = el.Name.LocalName.ToLowerInvariant();
            var text = el.Value.Trim();
            var key = tag switch
            {
                "invoiceno" or "invoicenumber" or "einvoicenumber" or "einvoiceno" or "fp_hm" or "fphm" or "发票号码" or "数电票号码" => No,
                "invoicecode" or "fpdm" or "发票代码" => "代码",
                "issuedate" or "issuetime" or "kprq" or "invoicedate" or "invoiceissuedate" or "invoiceissuetime" or "开票日期" => Date,
                "totalamttax" or "totaltaxincludedamount" or "taxinclusiveamount" or "taxinclusivetotalamount" or
                    "totalamountwithtax" or "totalamounttaxincluded" or "totalwithtax" or "jshj" or "价税合计" => Total,
                "sellername" or "xfmc" or "销售方名称" => "销售方",
                "buyername" or "gfmc" or "购买方名称" => "购买方",
                "sellertaxpayerid" or "sellertaxid" or "xfsbh" or "销售方纳税人识别号" => "销售方税号",
                "buyertaxpayerid" or "buyertaxid" or "gfsbh" or "购买方纳税人识别号" => "购买方税号",
                _ => ""
            };
            if (tag is "isred" or "isredinvoice" or "redflag" or "redinvoiceflag" or "红字标志" &&
                text.ToLowerInvariant() is "true" or "1" or "y" or "是" or "红字") ticket.Red = true;
            if (tag is "invoicetype" or "invoicetypename" or "发票类型" && text.Contains("红字")) ticket.Red = true;
            if (key != "") ticket.Set(key, text, $"{origin[..Math.Min(origin.Length, 100)]}/{el.Name.LocalName}");
        }
    }

    private static void Printed(string line, Ticket ticket, string origin, int page)
    {
        string text = Regex.Replace(line.Normalize(NormalizationForm.FormKC), @"\s+", "");
        if (text.Contains("红字发票") || text.Contains("红字增值税") || text.Contains("负数发票")) ticket.Red = true;
        void Match(string key, string pattern)
        {
            foreach (Match m in Regex.Matches(text, pattern, RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(200)))
                ticket.Set(key, m.Groups[1].Value, origin, page);
        }
        Match(No, @"(?:发票号码|数电票号码|发票号|票据号码|Invoice(?:Number|No\.?|#))[:#]?([0-9A-Za-z]{6,30})");
        Match("代码", @"(?:发票代码|InvoiceCode)[:#]?([0-9]{8,16})");
        Match(Date, @"(?:开票日期|开票时间|(?:Invoice)?Date):?([0-9]{4}[-/年]?[0-9]{1,2}[-/月]?[0-9]{1,2}日?)");
        // Keep dubious punctuation intact rather than accepting 320 from the OCR token “320·50”.
        Match(Total, @"(?:价税合计(?:\(小写\))?|\(小写\)|小写|GrandTotal|TotalWithTax|(?<![a-z])Total):?[¥￥$]?([−一+\-]?[0-9][0-9.,·。OIl]*)(?![A-Za-z0-9])");
    }

    private static void ReadOfd(string path, Ticket ticket)
    {
        using var zip = ZipFile.OpenRead(path);
        if (zip.Entries.Count > 2000 || zip.GetEntry("OFD.xml") == null)
            throw new InvalidDataException("OFD 缺少入口或包含过多部件。");
        var parts = zip.Entries.Where(e => e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (parts.Any(e => e.Length > MaxXml) || parts.Sum(e => e.Length) > 32L * 1024 * 1024)
            throw new InvalidDataException("OFD 中的 XML 部件过大。");
        int page = 0;
        foreach (var entry in parts.OrderBy(e => e.FullName, StringComparer.Ordinal))
        {
            using var source = entry.Open();
            var doc = Parse(source);
            if (doc.Root?.Name.LocalName != "Page")
            {
                Structured(doc, ticket, entry.FullName);
                continue;
            }
            page++;
            var fragments = new List<(double X, double Y, string Text)>();
            foreach (var code in doc.Descendants().Where(e => e.Name.LocalName == "TextCode"))
            {
                var boundary = code.Parent?.Attribute("Boundary")?.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                static double Coord(string? value) => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) ? n : 0;
                fragments.Add((Coord(boundary?.ElementAtOrDefault(0)) + Coord(code.Attribute("X")?.Value),
                    Coord(boundary?.ElementAtOrDefault(1)) + Coord(code.Attribute("Y")?.Value), code.Value));
            }
            foreach (var band in fragments.GroupBy(f => Math.Round(f.Y, 0)))
                Printed(string.Join(" ", band.OrderBy(f => f.X).Select(f => f.Text)), ticket,
                    $"{entry.FullName[..Math.Min(entry.FullName.Length, 100)]} Y={band.Key}", page);
        }
        ticket.Method = ticket.Evidence.Any(s => s.Contains(".xml/")) ? "OFD / XML" : "OFD / TextCode";
        if (ticket.Evidence.Count == 0) ticket.Problems.Add("未找到支持的 OFD 字段，图片版或字形编码版请另提供 XML、PDF 或图片");
    }
}
