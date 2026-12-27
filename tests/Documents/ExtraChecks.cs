using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using PdfSharp.Pdf.IO;

namespace OfficeFlow;

// Reuse the product's native, offline PPTX writer and add distinct synthetic text per slide.
public static partial class SlideExport
{
    private sealed record PageImage(string Path, int Width, int Height);

    internal static void Fixture(string path, string png, params string[] labels)
    {
        using (var output = ZipFile.Open(path,ZipArchiveMode.Create))
            WriteDeck(output,labels.Select(_ => new PageImage(png,1600,900)).ToArray());
        using var deck = ZipFile.Open(path,ZipArchiveMode.Update);
        for (int i = 0; i < labels.Length; i++)
        {
            var entry = deck.GetEntry($"ppt/slides/slide{i + 1}.xml")!;
            var slide = Notifications.ReadXml(entry);
            slide.Descendants(P + "spTree").First().Add(new XElement(P + "sp",
                new XElement(P + "nvSpPr",new XElement(P + "cNvPr",new XAttribute("id",7),new XAttribute("name","测试标题")),
                    new XElement(P + "cNvSpPr"),new XElement(P + "nvPr")),new XElement(P + "spPr"),
                new XElement(P + "txBody",new XElement(A + "bodyPr"),new XElement(A + "lstStyle"),
                    new XElement(A + "p",new XElement(A + "r",new XElement(A + "t",labels[i]))))));
            using var file = entry.Open();
            file.SetLength(0);
            slide.Save(file,SaveOptions.DisableFormatting);
        }
        // Exercise slide → notes → same slide, plus chart → embedded data.
        void Edit(string name,Action<XElement> changes)
        {
            var e=deck.GetEntry(name)!;
            var xml=Notifications.ReadXml(e).Root!;
            changes(xml);
            using var file=e.Open();
            file.SetLength(0);
            xml.Save(file,SaveOptions.DisableFormatting);
        }
        Edit("[Content_Types].xml",root=>root.Add(
            Part("notesSlides/notesSlide1","presentationml.notesSlide"),
            Part("notesMasters/notesMaster1","presentationml.notesMaster"),
            Part("charts/chart1","drawingml.chart"),
            new XElement(Types+"Override",new XAttribute("PartName","/ppt/embeddings/data1.xlsx"),
                new XAttribute("ContentType","application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"))));
        XElement RelNode(string id,string kind,string target) =>
            new(Rel+"Relationship",new XAttribute("Id",id),new XAttribute("Type",R.NamespaceName+"/"+kind),new XAttribute("Target",target));
        Edit("ppt/slides/_rels/slide1.xml.rels",links=>links.Add(
            RelNode("rId3","notesSlide","../notesSlides/notesSlide1.xml"),
            RelNode("rId4","chart","../charts/chart1.xml")));
        Edit("ppt/_rels/presentation.xml.rels",links=>links.Add(RelNode("rId20","notesMaster","notesMasters/notesMaster1.xml")));
        Edit("ppt/presentation.xml",main=>main.Element(P+"sldMasterIdLst")!.AddAfterSelf(
            new XElement(P+"notesMasterIdLst",new XElement(P+"notesMasterId",new XAttribute(R+"id","rId20")))));
        Xml(deck,"ppt/notesMasters/notesMaster1.xml",Presentation("notesMaster",new XElement(P+"cSld",Group())));
        Xml(deck,"ppt/notesSlides/notesSlide1.xml",Presentation("notes",new XElement(P+"cSld",new XAttribute("name","备注"+labels[0]),Group())));
        Relations(deck,"ppt/notesSlides/_rels/notesSlide1.xml.rels",("slide","../slides/slide1.xml"),("notesMaster","../notesMasters/notesMaster1.xml"));
        Relations(deck,"ppt/notesMasters/_rels/notesMaster1.xml.rels",("theme","../theme/theme1.xml"));
        XNamespace c="http://schemas.openxmlformats.org/drawingml/2006/chart";
        Xml(deck,"ppt/charts/chart1.xml",new XElement(c+"chartSpace",new XElement(c+"chart"),new XElement(c+"externalData",new XAttribute(R+"id","rId1"))));
        Relations(deck,"ppt/charts/_rels/chart1.xml.rels",("package","../embeddings/data1.xlsx"));
        using var sample=new StreamWriter(deck.CreateEntry("ppt/embeddings/data1.xlsx").Open());
        sample.Write("data:"+labels[0]); // Synthetic marker checking exact binary preservation, not an actual spreadsheet.
    }
}

internal static class ExtraChecks
{
    private static XDocument Read(string path, string name)
    {
        using var zip = ZipFile.OpenRead(path);
        return Notifications.ReadXml(zip.GetEntry(name));
    }

    internal static void Verify(string dir, string template, string doc, string pdf, string png, Action<bool,string> check)
    {
        int messages = 0;
        Progress.OnReport = (_,_,_) => messages++;
        string P(string leaf) => Path.Combine(dir,leaf);
        JsonElement Run(string action, string sub, string[] files, object? options = null)
        {
            var payload = JsonSerializer.SerializeToElement(new { files, options });
            return JsonSerializer.SerializeToElement(DocumentExtras.Run(action,payload,P(sub))).GetProperty("items");
        }
        bool Done(JsonElement item) => item.GetProperty("state").GetString() == "done";
        string Reason(JsonElement item) => item.GetProperty("reason").GetString()!;
        string Output(string sub, JsonElement item)
        {
            if (!Done(item)) throw new Exception(Reason(item));
            return Path.Combine(P(sub),item.GetProperty("file").GetString()!);
        }
        var empty = Run("wordCheck","漏填",[template,doc]);
        check(empty.EnumerateArray().Any(x=>Reason(x).Contains("{{姓名}}")) && Done(empty[empty.GetArrayLength()-1]),"跨片段漏填检查和通过项");
        var copy = P("带页眉表格.docx");
        File.Copy(doc,copy);
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        using (var zip = ZipFile.Open(copy,ZipArchiveMode.Update))
        {
            using var writer = new StreamWriter(zip.CreateEntry("word/header1.xml").Open());
            writer.Write($"<w:hdr xmlns:w='{w}'><w:tbl><w:tr><w:tc><w:p><w:pPr><w:pStyle w:val='Heading1'/></w:pPr><w:r><w:t>{{{{单</w:t></w:r><w:r><w:t>位}}}}</w:t></w:r></w:p></w:tc></w:tr></w:tbl></w:hdr>");
        }
        var head = Run("wordCheck","页眉漏填",[copy])[0];
        check(!Done(head) && Reason(head).Contains("页眉") && Reason(head).Contains("表格") && Reason(head).Contains("{{单位}}"),"页眉表格漏填定位");
        var styled = Run("wordStyle","统一",[copy],new { style="标题 1",font="楷体",fontSize="16.5" })[0];
        var stylePath = Output("统一",styled);
        var h = Read(stylePath,"word/header1.xml");
        check(h.Descendants(w+"rFonts").All(f => f.Attribute(w+"eastAsia")!.Value == "楷体") &&
            h.Descendants(w+"sz").Count(e => (string?)e.Attribute(w+"val")=="33")==2,"限定样式、字体和半磅字号");
        check(!Read(stylePath,"word/document.xml").ToString().Contains("楷体"),"正文其他样式不变");
        check(!Done(Run("wordStyle","无此样式",[copy],new { style="不存在" })[0]),"未匹配样式不输出");

        var saved = File.ReadAllBytes(pdf);
        // Explicit opt-in only. The Office adapter refuses to touch an existing Word session.
        if (Environment.GetEnvironmentVariable("OFFICEFLOW_TEST_WORD_SMOKE") == "1")
        {
            var result = Notifications.OfficeToPdf(doc,P("原生测试.pdf"),"word");
            Console.WriteLine($"Word 导出 {result.Pages} 页。{result.Note}");
            check(result.Pages == 1,"Word 单页导出");
        }
        if (Environment.GetEnvironmentVariable("OFFICEFLOW_TEST_LIBRE_SMOKE") == "1")
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var result = Notifications.OfficeToPdf(doc,P("内置转换测试.pdf"),"builtin");
            Console.WriteLine($"LibreOffice 导出 {result.Pages} 页，用时 {timer.Elapsed.TotalSeconds:F1} 秒。{result.Note}");
            check(result.Pages == 1,"LibreOffice 单页导出");
        }
        var rotated = Output("旋转",Run("pdfRotate","旋转",[pdf],new { rotation=90,pages="1,3,3" })[0]);
        using (var read = PdfReader.Open(rotated,PdfDocumentOpenMode.Import))
            check(Enumerable.Range(0,4).Select(i=>read.Pages[i].Rotate).SequenceEqual([90,0,90,0]),"按页旋转、重复去重");
        var back = Output("回转",Run("pdfRotate","回转",[rotated],new { rotation="270",pages="1,3" })[0]);
        using (var read = PdfReader.Open(back,PdfDocumentOpenMode.Import))
            check(Enumerable.Range(0,4).All(i=>read.Pages[i].Rotate==0),"旋转基于原方向叠加");
        check(!Done(Run("pdfRotate","非法旋转",[pdf],new { pages="3,7" })[0]) && !Directory.EnumerateFileSystemEntries(P("非法旋转")).Any(),"非法旋转不留部分文件");
        check(saved.SequenceEqual(File.ReadAllBytes(pdf)),"旋转保留输入原件");
        if (OperatingSystem.IsWindows())
        {
            var req = JsonSerializer.SerializeToElement(new { action="pdfRotate",files=new[]{pdf},options=new{pages="3,1,3",rotation="90"} });
            var previews = JsonSerializer.SerializeToElement(DocumentExtras.Preview(req));
            var thumbs = previews.GetProperty("pages");
            check(previews.GetProperty("total").GetInt32()==4 && thumbs.GetArrayLength()==2 && thumbs[0].GetProperty("page").GetInt32()==1,"旋转预览按原页序去重");
            check(thumbs[0].GetProperty("width").GetInt32()>thumbs[0].GetProperty("height").GetInt32() && thumbs[0].GetProperty("rotation").GetInt32()==90,"旋转预览尺寸与方向");
            var req2 = JsonSerializer.SerializeToElement(new { action="pdfPages",files=new[]{rotated},options=new{pages="3,1,3"} });
            var exact = JsonSerializer.SerializeToElement(DocumentExtras.Preview(req2)).GetProperty("pages");
            check(exact.GetArrayLength()==3 && exact[0].GetProperty("image").GetString()==thumbs[1].GetProperty("image").GetString(),"预览与另存后图片一致");
            string folder = Directory.CreateDirectory(P("渲染 长图")).FullName;
            DocumentExtras.Render(pdf,folder,"long",4);
            var bytes = File.ReadAllBytes(Path.Combine(folder,"1.png"));
            check(BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20))==5120,"长图合并 4 页");
            var pages = Directory.CreateDirectory(P("渲染 逐页")).FullName;
            DocumentExtras.Render(pdf,pages,"slide",4);
            check(Directory.GetFiles(pages,"*.png").Length==4,"导出四张逐页图");
            var pngData=File.ReadAllBytes(Path.Combine(pages,"1.png"));
            check(BinaryPrimitives.ReadInt32BigEndian(pngData.AsSpan(20))==1920,"不同桌面缩放比例下仍按目标像素输出");
            string tall = P("超长.pdf");
            using (var src = PdfReader.Open(pdf,PdfDocumentOpenMode.Import))
            using (var big = new PdfSharp.Pdf.PdfDocument())
            {
                for (int i = 0; i < 25; i++) big.AddPage(src.Pages[0]);
                PdfTools.Save(big,tall);
            }
            string refused = Directory.CreateDirectory(P("超长未输出")).FullName;
            try { DocumentExtras.Render(tall,refused,"long",25); throw new Exception("超长图应拒绝"); }
            catch(InvalidDataException ex){ check(ex.Message.Contains("30,000")&&!Directory.EnumerateFileSystemEntries(refused).Any(),"超长图拒绝且不留部分输出"); }
        }
        string d1=P("培训甲.pptx"), d2=P("培训乙.pptx");
        SlideExport.Fixture(d1,png,"甲-首","甲-末");
        SlideExport.Fixture(d2,png,"乙-首");
        byte[] d1Original = File.ReadAllBytes(d1);
        var merged = Output("合并课件",Run("pptMerge","合并课件",[d2,d1])[0]);
        check(Read(merged,"ppt/slides/slide1.xml").Root!.Value=="乙-首" && Read(merged,"ppt/slides/slide3.xml").Root!.Value=="甲-末","PPT 合并保留输入页序");
        check(Read(merged,"ppt/presentation.xml").Descendants().Count(x=>x.Name.LocalName=="sldMasterId")==2,"母版分别保留");
        check(Read(merged,"ppt/notesSlides/_rels/notesSlide2.xml.rels").Root!.Elements().Any(e=>(string?)e.Attribute("Target")=="../slides/slide2.xml"),
            "备注回链随合并页序调整");
        check(Read(merged,"ppt/charts/_rels/chart2.xml.rels").Root!.Elements().Any(e=>(string?)e.Attribute("Target")=="../embeddings/data2.xlsx"),
            "图表关联独立的数据文件");
        var split = Run("pptSplit","分拆课件",[merged]);
        check(split.GetArrayLength()==3,"PPT 逐页拆分");
        var second = Output("分拆课件",split[1]);
        using (var unpacked = ZipFile.OpenRead(second))
        {
            check(unpacked.GetEntry("ppt/slides/slide2.xml")==null && unpacked.Entries.Count(e=>e.FullName.StartsWith("ppt/media/"))==1 &&
                Read(second,"ppt/slides/slide1.xml").Root!.Value=="甲-首","拆分不留其他页及其图片");
            using var sample=new StreamReader(unpacked.GetEntry("ppt/embeddings/data1.xlsx")!.Open());
            check(sample.ReadToEnd()=="data:甲-首" && unpacked.GetEntry("ppt/embeddings/data2.xlsx")==null,"拆分保留本页图表数据且不泄露其他页数据");
            check(Read(second,"ppt/notesSlides/notesSlide1.xml").ToString().Contains("备注甲-首"),"拆分保留对应的备注");
        }
        var fonts = Output("修改字体",Run("pptFont","修改字体",[merged],new { font="仿宋" })[0]);
        check(Read(fonts,"ppt/slides/slide2.xml").Descendants().Any(x=>x.Name.LocalName=="ea"&&(string?)x.Attribute("typeface")=="仿宋"),"PPT 文字字体");
        check(Read(fonts,"ppt/theme/theme1.xml").Descendants().Any(x=>x.Name.LocalName=="latin"&&(string?)x.Attribute("typeface")=="仿宋"),"PPT 主题字体");
        var broken = P("缺失资源.pptx");
        File.Copy(d2,broken);
        using (var pack = ZipFile.Open(broken,ZipArchiveMode.Update)) pack.GetEntry("ppt/media/image1.png")!.Delete();
        check(!Done(Run("pptMerge","损坏课件",[d1,broken])[0]) && !Directory.EnumerateFileSystemEntries(P("损坏课件")).Any(),"损坏课件整批不合并");
        check(d1Original.SequenceEqual(File.ReadAllBytes(d1)),"PPT 原件保留");
        string old = P("伪装.doc");
        File.Copy(doc,old);
        check(!Done(Run("officeUpgrade","旧格式",[old])[0]),"伪装旧格式拒绝");
        check(messages>0,"文档任务报告进度");
        Progress.OnReport = null;
    }
}
