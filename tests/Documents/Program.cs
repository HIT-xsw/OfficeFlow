using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using OfficeFlow;
using PdfSharp.Pdf.IO;

public static class DocumentChecks
{
    public static void Main()
    {
        var dir = Directory.CreateTempSubdirectory("OfficeFlow-document-checks-");
        try { Verify(dir.FullName); }
        finally { dir.Delete(recursive: true); }
    }

    public static void Verify(string dir)
    {
        Directory.CreateDirectory(dir);
        int checks = 0;
        void Check(bool success, string name)
        {
            if (!success) throw new Exception(name);
            checks++;
        }
        void Reject(Action action, string label)
        {
            try { action(); }
            catch (InvalidDataException) { checks++; return; }
            throw new Exception("应拒绝：" + label);
        }
        string PathOf(string name) => Path.Combine(dir, name);
        var csv = PathOf("报名 名单.csv");
        File.WriteAllText(csv, "编号,姓名,单位,报到地点\r\n0007,王小宁,\"晨光,中学\",\"多行\r\n地点\"\r\n\r\n0008,\"张\"\"华\",教师组,",
            new UTF8Encoding(true));
        var grid = Notifications.ReadTable(csv);
        Check(grid.Length == 4 && grid[0][0] == "编号" && grid[1][0] == "0007", "BOM 与前导零");
        Check(grid[1][2] == "晨光,中学" && grid[1][3] == "多行\r\n地点", "引号内逗号和换行");
        Check(grid[2].All(string.IsNullOrEmpty) && grid[3][1] == "张\"华" && grid[3][3] == "", "间隔空行与双引号");
        File.WriteAllText(PathOf("破损.csv"), "标题\n\"未结束");
        Reject(() => Notifications.ReadTable(PathOf("破损.csv")), "CSV 引号");
        var book = PathOf("名单.xlsx");
        MakeWorkbook(book);
        var x = Notifications.ReadTable(book);
        Check(x.Length == 3 && x[0][0] == "编号" && x[0][1] == "姓名" && x[1][0] == "", "工作表引用、共享字符串和间隔行");
        Check(x[2][0] == "0007" && x[2][1] == "张华" && x[2][2] == "" && x[2][3] == "=1+2", "富文本、格式化编号、空列、公式原文");

        var template = Notifications.CreateDemoTemplate(dir);
        var row = new Dictionary<string, string> { ["编号"] = "0007", ["姓名"] = "王小宁", ["单位"] = "晨光中学", ["报到地点"] = "明德楼 203 室" };
        var before = File.ReadAllBytes(template);
        Check(Notifications.GetText(template).Contains("{{姓名}}"), "跨 run 占位符");
        var doc = PathOf("王小宁.docx");
        Notifications.FillDocx(row, template, doc);
        var filled = Notifications.GetText(doc);
        Check(!filled.Contains("{{") && row.Values.All(v => filled.Contains(v)), "跨 run 填充");
        Check(before.SequenceEqual(File.ReadAllBytes(template)), "模板保持原样");
        Reject(() => Notifications.FillDocx(row, template, doc), "已有 DOCX");
        var pdf = PathOf("王小宁.pdf");
        Check(Notifications.Render(row, template, pdf, "builtin") == "" && PageCount(pdf) == 1, "中文单页通知");
        var pdfBefore = File.ReadAllBytes(pdf);
        Reject(() => Notifications.Render(row, template, pdf, "builtin"), "已有 PDF");
        Check(File.ReadAllBytes(pdf).SequenceEqual(pdfBefore), "已有 PDF 保持原样");
        var two = PathOf("双页.pdf");
        Check(Notifications.Render(row, "{{编号}}\f第二页", two, "builtin").Contains("换页") && PageCount(two) == 2, "手工分页");
        var longDoc = PathOf("长文.pdf");
        Check(Notifications.Render(row, new string('测', 1300), longDoc, "builtin").Contains("换页") && PageCount(longDoc) > 1, "自动换页");
        row["报到地点"] = " ";
        Reject(() => Notifications.Render(row, template, PathOf("缺项.pdf"), "builtin"), "漏填");
        Check(!File.Exists(PathOf("缺项.pdf")), "漏填时没有文件");

        JsonElement Run(string action, string folder, string[] files, string mark = "培训资料", string pages = "")
        {
            var args = JsonSerializer.SerializeToElement(new { files, options = new { text = mark, engine = "libreoffice", pages } });
            var response = PdfTools.Run(action, args, PathOf(folder));
            return JsonSerializer.SerializeToElement(response).GetProperty("items");
        }
        var merged = Run("pdfMerge", "合并", [two, pdf]);
        string mergedPath = Path.Combine(PathOf("合并"), merged[0].GetProperty("file").GetString()!);
        Check(merged[0].GetProperty("state").GetString() == "done" && PageCount(mergedPath) == 3, "PDF 合并");
        var split = Run("pdfSplit", "拆分", [mergedPath]);
        Check(split.GetArrayLength() == 3 && Directory.GetFiles(PathOf("拆分")).All(p => PageCount(p) == 1), "逐页拆分");
        var originalFour = PathOf("图形四页.pdf");
        MakePdf(originalFour, 4, 8192);
        var beforePages = File.ReadAllBytes(originalFour);
        var selected = Run("pdfPages", "选页", [originalFour], pages: "3,1,2-4");
        Check(selected[0].GetProperty("state").GetString() == "done", "选页结果");
        using (var reordered = PdfReader.Open(Directory.GetFiles(PathOf("选页")).Single(), PdfDocumentOpenMode.Import))
            Check(reordered.Pages.Cast<PdfSharp.Pdf.PdfPage>().Select(p => (int)p.Width.Point).SequenceEqual([403,401,402,403,404]), "顺序、区间与重复页码");
        foreach (string value in new[] { "1,2-9", "3,0", "2,4-3", "2,,3", "1,", "1,2-3-4", "", "1,2.5" })
        {
            var badSelection = Run("pdfPages", "越界", [originalFour], pages: value);
            Check(badSelection[0].GetProperty("state").GetString() == "review" && !Directory.EnumerateFileSystemEntries(PathOf("越界")).Any(), "非法页码零输出 " + value);
        }
        var compact = Run("pdfCompress", "压缩", [originalFour]);
        Check(compact[0].GetProperty("state").GetString() == "done" && compact[0].GetProperty("file").GetString() != "", "有压缩收益");
        var small = Directory.GetFiles(PathOf("压缩")).Single();
        Check(new FileInfo(small).Length < beforePages.Length && PageCount(small) == 4, "无损压缩体积与页数");
        Check(File.ReadAllBytes(originalFour).SequenceEqual(beforePages), "选页与压缩不修改原件");
        var tiny = PathOf("最简页.pdf");
        MakePdf(tiny, 1, 0);
        var noGain = Run("pdfCompress", "无收益", [tiny]);
        Check(noGain[0].GetProperty("state").GetString() == "done" && noGain[0].GetProperty("reason").GetString()!.Contains("未创建")
              && !Directory.EnumerateFileSystemEntries(PathOf("无收益")).Any(), "无压缩收益时零输出");
        var stamped = Run("pdfWatermark", "水印", [two, pdf]);
        Check(stamped.EnumerateArray().All(i => i.GetProperty("state").GetString() == "done") &&
            Directory.GetFiles(PathOf("水印")).Sum(PageCount) == 3, "中文水印和页数");
        Check(pdfBefore.SequenceEqual(File.ReadAllBytes(pdf)), "水印另存");
        var invalid = PathOf("损坏.pdf");
        File.WriteAllText(invalid, "不是 PDF");
        var broken = Run("pdfMerge", "中止", [pdf, invalid]);
        Check(broken[0].GetProperty("state").GetString() == "review" && !Directory.EnumerateFileSystemEntries(PathOf("中止")).Any(), "损坏输入不能悄悄合并");
        var oneImage = PathOf("仅测试.png");
        File.WriteAllBytes(oneImage, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="));
        var combined = Run("imagesPdf", "图片", [oneImage, oneImage]);
        Check(combined[0].GetProperty("state").GetString() == "done" && PageCount(Directory.GetFiles(PathOf("图片")).Single()) == 2, "图片合订");
        var invalidOffice = PathOf("模拟带宏.docx");
        File.Copy(template, invalidOffice);
        // An empty entry exercises the rejection path without loading any real macro or Office application.
        using (var zip = ZipFile.Open(invalidOffice, ZipArchiveMode.Update)) zip.CreateEntry("word/vbaProject.bin");
        var rejected = Run("officePdf", "拦截", [invalidOffice]);
        Check(rejected[0].GetProperty("state").GetString() == "review" &&
              rejected[0].GetProperty("reason").GetString()!.Contains("活动内容") &&
              !Directory.EnumerateFileSystemEntries(PathOf("拦截")).Any(), "在启动 Office 前拦截伪装宏");
        ExtraChecks.Verify(dir, template, doc, originalFour, oneImage, Check);
        Console.WriteLine($"通过 {checks} 项文档检查。");
    }

    // No fonts or third-party fixtures. Each page has its own width and vector rectangle.
    private static void MakePdf(string path, int count, int padding)
    {
        var src = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        void Obj(string body)
        {
            offsets.Add(src.Length);
            src.Append($"{offsets.Count} 0 obj\n{body}\nendobj\n");
        }
        Obj("<< /Type /Catalog /Pages 2 0 R >>");
        var kids = string.Join(" ", Enumerable.Range(0, count).Select(i => $"{3 + i * 2} 0 R"));
        Obj($"<< /Type /Pages /Count {count} /Kids [{kids}] >>");
        for (int i = 0; i < count; i++)
        {
            Obj($"<< /Type /Page /Parent 2 0 R /Resources << >> /MediaBox [0 0 {401+i} 700] /Contents {4 + i * 2} 0 R >>");
            var ops = $"q 0 0.4 0.6 rg 20 50 {40 + i * 36} 120 re f Q\n" + new string(' ', padding);
            Obj($"<< /Length {ops.Length} >>\nstream\n{ops}\nendstream");
        }
        int start = src.Length;
        src.Append($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var ofs in offsets) src.Append($"{ofs:D10} 00000 n \n");
        src.Append($"trailer\n<< /Root 1 0 R /Size {offsets.Count + 1} >>\nstartxref\n{start}\n%%EOF\n");
        File.WriteAllText(path, src.ToString(), Encoding.ASCII);
    }

    private static int PageCount(string path)
    {
        using var pdf = PdfReader.Open(path, PdfDocumentOpenMode.Import);
        return pdf.PageCount;
    }

    private static void MakeWorkbook(string path)
    {
        using var file = ZipFile.Open(path, ZipArchiveMode.Create);
        void Add(string name, string content)
        {
            using var w = new StreamWriter(file.CreateEntry(name).Open());
            w.Write(content);
        }
        const string x = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        const string r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        Add("xl/workbook.xml", $"<workbook xmlns='{x}' xmlns:r='{r}'><sheets><sheet name='名单' r:id='rId42'/></sheets></workbook>");
        Add("xl/_rels/workbook.xml.rels", $"<Relationships xmlns='http://schemas.openxmlformats.org/package/2006/relationships'><Relationship Id='rId42' Target='/xl/worksheets/sheet9.xml' Type='{r}/worksheet'/></Relationships>");
        Add("xl/sharedStrings.xml", $"<sst xmlns='{x}'><si><t>姓名</t></si><si><r><t>张</t></r><r><t>华</t></r></si></sst>");
        Add("xl/styles.xml", $"<styleSheet xmlns='{x}'><numFmts><numFmt numFmtId='164' formatCode='0000'/></numFmts><cellXfs><xf numFmtId='0'/><xf numFmtId='164'/></cellXfs></styleSheet>");
        Add("xl/worksheets/sheet9.xml", $"""
            <worksheet xmlns="{x}"><sheetData>
            <row r="1"><c r="A1" t="inlineStr"><is><t>编号</t></is></c><c r="B1" t="s"><v>0</v></c></row>
            <row r="3"><c r="A3" s="1"><v>7</v></c><c r="B3" t="s"><v>1</v></c><c r="D3"><f>1+2</f><v>0</v></c></row>
            </sheetData></worksheet>
            """);
    }
}
