using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;

namespace OfficeFlow;

public static partial class SlideExport
{
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Types = "http://schemas.openxmlformats.org/package/2006/content-types";

    private static void Xml(ZipArchive zip, string part, XElement root)
    {
        using var file = zip.CreateEntry(part, CompressionLevel.Fastest).Open();
        root.Save(file, SaveOptions.DisableFormatting);
    }

    private static void Relations(ZipArchive zip, string file, params (string Type, string Target)[] links)
    {
        Xml(zip,file,new XElement(Rel+"Relationships",links.Select((link,i) =>
            new XElement(Rel+"Relationship",new XAttribute("Id","rId"+(i+1)),
                new XAttribute("Type",R.NamespaceName+"/"+link.Type),new XAttribute("Target",link.Target)))));
    }

    private static XElement Part(string file, string type) =>
        new(Types+"Override",new XAttribute("PartName","/ppt/"+file+".xml"),
            new XAttribute("ContentType","application/vnd.openxmlformats-officedocument."+type+"+xml"));

    private static XElement Presentation(string tag, params object[] content) =>
        new(P+tag,new XAttribute(XNamespace.Xmlns+"p",P.NamespaceName),new XAttribute(XNamespace.Xmlns+"a",A.NamespaceName),
            new XAttribute(XNamespace.Xmlns+"r",R.NamespaceName),content);

    private static XElement Group(params XElement[] shapes) =>
        new(P+"spTree",
            new XElement(P+"nvGrpSpPr",
                new XElement(P+"cNvPr",new XAttribute("id",1),new XAttribute("name","")),
                new XElement(P+"cNvGrpSpPr"),new XElement(P+"nvPr")),
            new XElement(P+"grpSpPr"),shapes);

    private static XElement MasterColors() => new(P+"clrMapOvr",new XElement(A+"masterClrMapping"));

    private static void WriteDeck(ZipArchive zip, IReadOnlyList<PageImage> pages)
    {
        var numbers = Enumerable.Range(1,pages.Count);
        Xml(zip,"[Content_Types].xml",new XElement(Types+"Types",
            new XElement(Types+"Default",new XAttribute("Extension","rels"),
                new XAttribute("ContentType","application/vnd.openxmlformats-package.relationships+xml")),
            new XElement(Types+"Default",new XAttribute("Extension","xml"),new XAttribute("ContentType","application/xml")),
            new XElement(Types+"Default",new XAttribute("Extension","png"),new XAttribute("ContentType","image/png")),
            Part("presentation","presentationml.presentation.main"),Part("slideMasters/slideMaster1","presentationml.slideMaster"),
            Part("slideLayouts/slideLayout1","presentationml.slideLayout"),Part("theme/theme1","theme"),
            numbers.Select(n=>Part("slides/slide"+n,"presentationml.slide"))));
        Relations(zip,"_rels/.rels",("officeDocument","ppt/presentation.xml"));

        // PPTX has one canvas for the entire presentation. Use the first page to
        // set its orientation and aspect ratio, subject to the one-inch minimum.
        var first = pages[0];
        double scale = 12_192_000d / Math.Max(first.Width,first.Height);
        int cx = Math.Max(914_400,(int)Math.Round(first.Width * scale));
        int cy = Math.Max(914_400,(int)Math.Round(first.Height * scale));
        Xml(zip,"ppt/presentation.xml",Presentation("presentation",
            new XElement(P+"sldMasterIdLst",new XElement(P+"sldMasterId",
                new XAttribute("id",2147483648U),new XAttribute(R+"id","rId1"))),
            new XElement(P+"sldIdLst",numbers.Select(n=>new XElement(P+"sldId",
                new XAttribute("id",255+n),new XAttribute(R+"id","rId"+(n+1))))),
            new XElement(P+"sldSz",new XAttribute("cx",cx),new XAttribute("cy",cy),new XAttribute("type","custom")),
            new XElement(P+"notesSz",new XAttribute("cx",6858000),new XAttribute("cy",9144000))));
        Relations(zip,"ppt/_rels/presentation.xml.rels",
            numbers.Select(n=>("slide","slides/slide"+n+".xml")).Prepend(("slideMaster","slideMasters/slideMaster1.xml")).ToArray());
        Xml(zip,"ppt/slideMasters/slideMaster1.xml",Presentation("sldMaster",
            new XElement(P+"cSld",
                new XElement(P+"bg",new XElement(P+"bgPr",new XElement(A+"solidFill",
                    new XElement(A+"srgbClr",new XAttribute("val","FFFFFF"))))),
                Group()),
            new XElement(P+"clrMap",new XAttribute("bg1","lt1"),new XAttribute("tx1","dk1"),
                new XAttribute("bg2","lt2"),new XAttribute("tx2","dk2"),
                Enumerable.Range(1,6).Select(n=>new XAttribute("accent"+n,"accent"+n)),
                new XAttribute("hlink","hlink"),new XAttribute("folHlink","folHlink")),
            new XElement(P+"sldLayoutIdLst",new XElement(P+"sldLayoutId",
                new XAttribute("id",2147483649U),new XAttribute(R+"id","rId1")))));
        Relations(zip,"ppt/slideMasters/_rels/slideMaster1.xml.rels",
            ("slideLayout","../slideLayouts/slideLayout1.xml"),("theme","../theme/theme1.xml"));
        Xml(zip,"ppt/slideLayouts/slideLayout1.xml",Presentation("sldLayout",
            new XAttribute("type","blank"),new XAttribute("preserve",1),
            new XElement(P+"cSld",new XAttribute("name","空白"),Group()),MasterColors()));
        Relations(zip,"ppt/slideLayouts/_rels/slideLayout1.xml.rels",("slideMaster","../slideMasters/slideMaster1.xml"));
        Xml(zip,"ppt/theme/theme1.xml",Theme());

        foreach (int n in numbers)
        {
            var image = pages[n-1];
            double fit = Math.Min((double)cx/image.Width,(double)cy/image.Height);
            int w = Math.Max(1,(int)Math.Round(image.Width*fit));
            int h = Math.Max(1,(int)Math.Round(image.Height*fit));
            var photo = new XElement(P+"pic",
                new XElement(P+"nvPicPr",
                    new XElement(P+"cNvPr",new XAttribute("id",2),new XAttribute("name","PDF 第 "+n+" 页")),
                    new XElement(P+"cNvPicPr",new XElement(A+"picLocks",new XAttribute("noChangeAspect",1))),
                    new XElement(P+"nvPr")),
                new XElement(P+"blipFill",new XElement(A+"blip",new XAttribute(R+"embed","rId2")),
                    new XElement(A+"stretch",new XElement(A+"fillRect"))),
                new XElement(P+"spPr",
                    new XElement(A+"xfrm",
                        new XElement(A+"off",new XAttribute("x",(cx-w)/2),new XAttribute("y",(cy-h)/2)),
                        new XElement(A+"ext",new XAttribute("cx",w),new XAttribute("cy",h))),
                    new XElement(A+"prstGeom",new XAttribute("prst","rect"),new XElement(A+"avLst"))));
            Xml(zip,"ppt/slides/slide"+n+".xml",Presentation("sld",
                new XElement(P+"cSld",Group(photo)),MasterColors()));
            Relations(zip,"ppt/slides/_rels/slide"+n+".xml.rels",
                ("slideLayout","../slideLayouts/slideLayout1.xml"),("image","../media/image"+n+".png"));
            using var input=File.OpenRead(image.Path);
            using var part=zip.CreateEntry("ppt/media/image"+n+".png",CompressionLevel.NoCompression).Open();
            input.CopyTo(part);
        }
    }

    private static XElement Theme()
    {
        string[] slots = ["dk1","lt1","dk2","lt2","accent1","accent2","accent3","accent4","accent5","accent6","hlink","folHlink"];
        string[] colors = ["000000","FFFFFF","263A34","EDF4F1","147C60","366BB2","B65440","A66A18","6B60B1","68746E","005494","74499A"];
        XElement Fill() => new(A+"solidFill",new XElement(A+"schemeClr",new XAttribute("val","phClr")));
        XElement Font(string tag) => new(A+tag,
            new XElement(A+"latin",new XAttribute("typeface","Arial")),
            new XElement(A+"ea",new XAttribute("typeface","Microsoft YaHei")),
            new XElement(A+"cs",new XAttribute("typeface","Arial")));
        return new XElement(A+"theme",new XAttribute(XNamespace.Xmlns+"a",A.NamespaceName),
            new XAttribute("name","OfficeFlow"),
            new XElement(A+"themeElements",
                new XElement(A+"clrScheme",new XAttribute("name","OfficeFlow"),
                    slots.Select((name,i)=>new XElement(A+name,new XElement(A+"srgbClr",new XAttribute("val",colors[i]))))),
                new XElement(A+"fontScheme",new XAttribute("name","OfficeFlow"),Font("majorFont"),Font("minorFont")),
                new XElement(A+"fmtScheme",new XAttribute("name","OfficeFlow"),
                    new XElement(A+"fillStyleLst",Fill(),Fill(),Fill()),
                    new XElement(A+"lnStyleLst",Enumerable.Range(1,3).Select(n=>new XElement(A+"ln",new XAttribute("w",n*6350),Fill()))),
                    new XElement(A+"effectStyleLst",Enumerable.Range(1,3).Select(_=>new XElement(A+"effectStyle",new XElement(A+"effectLst")))),
                    new XElement(A+"bgFillStyleLst",Fill(),Fill(),Fill()))));
    }
}
