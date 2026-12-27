using PdfSharp.Pdf.IO;
using PdfSharp.Drawing;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OfficeFlow;
internal static class Marking {
    record Target(string Key,string Label,string Source,string Text,string Error);
    static IEnumerable<Target> Targets(JsonElement a){
        var opt=a.J("options");
        var files=a.Inputs();
        if(a.S("action")!="recipientMark"){
            int n=0;
            foreach(var f in files)
                yield return new((++n).ToString("D3"),Path.GetFileName(f),f,opt.S("text"),"");
            yield break;
        }
        if(files.Length!=1||a.J("auxFiles").ValueKind!=JsonValueKind.Array||a.J("auxFiles").GetArrayLength()!=1)
            throw new ArgumentException("请选择一份共用材料和一张收件名单。");
        var table=Notifications.ReadTable(a.J("auxFiles")[0].GetString()!);
        if(table.Length<2)throw new ArgumentException("名单需要表头与收件人。");
        string At(string[] row,int i)=>i<0?"":(row.ElementAtOrDefault(i)??"").Trim();
        var headers=table[0].Select(x=>x.Trim().TrimStart('\uFEFF')).ToList();
        int id=headers.IndexOf("编号"),person=headers.IndexOf("姓名"),usage=headers.IndexOf("用途");
        if(id<0||person<0||headers.Distinct().Count()!=headers.Count)throw new ArgumentException("请检查名单的编号、姓名列和重复表头。");
        var recipients=table.Skip(1).Select(row=>(key:At(row,id),label:At(row,person),purpose:usage<0?opt.S("purpose"):At(row,usage))).ToArray();
        var duplicates=recipients.GroupBy(t=>t.key,StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(var r in recipients){
            var bad=new[]{r.key,r.label,r.purpose}.Any(x=>string.IsNullOrWhiteSpace(x)||x.StartsWith('='));
            yield return new(r.key,r.label,files[0],$"{r.label} · {r.key} · {r.purpose}",
                bad?"请检查编号、姓名与用途，不能留空或使用公式。":duplicates.Contains(r.key)?"编号重复，请确认收件人。":"");
        }
    }
    static void Pdf(string source,string target,string text,string logo,int opacity){
        using var doc=PdfReader.Open(source,PdfDocumentOpenMode.Modify);
        using var icon=logo==""?null:XImage.FromFile(logo);
        foreach(var page in doc.Pages){
            using var g=XGraphics.FromPdfPage(page,XGraphicsPdfPageOptions.Append);
            double w=g.PageSize.Width,h=g.PageSize.Height;
            if(icon!=null){
                double scale=Math.Min(w*.22/icon.PixelWidth,h*.18/icon.PixelHeight);
                double width=icon.PixelWidth*scale,height=icon.PixelHeight*scale;
                g.DrawImage(icon,w*.95-width,h*.94-height,width,height);
            }
            if(text!=""){
                var face=NotificationPdf.WatermarkFont(text,40);
                double size=Math.Min(48,40*Math.Min(w,h)*.86/g.MeasureString(text,face).Width);
                if(size<6)throw new InvalidDataException("文字过长，请缩短水印。");
                var font=NotificationPdf.WatermarkFont(text,size);
                g.TranslateTransform(w/2,h/2);
                g.RotateTransform(-30);
                g.DrawString(text,font,new XSolidBrush(XColor.FromArgb(opacity,55,60,70)),0d,0d,XStringFormats.Center);
            }
        }
        doc.Save(target);
    }
    static string Write(JsonElement a,Target t,string dir,string name){
        var opts=a.J("options");
        string logo=a.S("logo");
        if(t.Error!="")throw new ArgumentException(t.Error);
        if(t.Text.Length>100||t.Text.Any(char.IsControl)||string.IsNullOrWhiteSpace(t.Text)&&logo=="")throw new ArgumentException("请提供 1 到 100 个字符或一张水印图。");
        if(logo!=""&&Path.GetExtension(logo).ToLowerInvariant() is not (".jpg" or ".png" or ".jpeg"))throw new ArgumentException("请选择 PNG 或 JPG 水印。");
        var pdf=Path.GetExtension(t.Source).Equals(".pdf",StringComparison.OrdinalIgnoreCase);
        var result=Path.Combine(dir,name+(pdf?".pdf":a.S("action")=="recipientMark"||opts.S("format")=="png"?".png":".jpg"));
        if(pdf) {
            int alpha=int.TryParse(opts.J("watermarkOpacity").ToString(),out var op)?Math.Clamp(op,5,95):32;
            Pdf(t.Source,result,t.Text,logo,255*alpha/100);
        }else{
            var options=JsonNode.Parse(opts.GetRawText())!.AsObject();options["text"]=t.Text;
            Tools.ProcessImage("imageWatermark",t.Source,result,JsonSerializer.SerializeToElement(options),logo);
        }
        return result;
    }
    internal static object Run(JsonElement a,string stage){
        var rows=Targets(a).ToArray();var items=new List<object>();
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var t in rows){
            Progress.Report("添加水印",items.Count+1,rows.Length);
            try{
                if(t.Error!="")throw new ArgumentException(t.Error);
                var name=Program.Safe(t.Key+"_"+(a.S("action")=="recipientMark"?t.Label:Path.GetFileNameWithoutExtension(t.Label)));
                if(!names.Add(name))throw new ArgumentException("文件名冲突，请检查收件编号。");
                var path=Write(a,t,stage,name);
                items.Add(new{key=t.Key,label=t.Label,state="done",file=Path.GetFileName(path),reason=t.Text});
            }catch(Exception ex){items.Add(new{key=t.Key,label=t.Label,state="review",file="",reason=ex.Message});}
        }
        return new{items,summary=$"检查 {items.Count} 项。请检查水印位置和关键信息。"};
    }
    internal static object Preview(JsonElement a,string data){
        var dest=Directory.CreateTempSubdirectory("OfficeFlow-preview-");
        try{
            string target,note;
            if(a.S("action") is "photo" or "resize"){
                target=Path.Combine(dest.FullName,"sample"+(a.S("action")=="resize"&&a.J("options").S("format")=="png"?".png":".jpg"));
                note=Tools.ProcessImage(a.S("action"),a.Inputs().First(),target,a.J("options"));
            }else{
                var row=Targets(a).FirstOrDefault(t=>t.Error=="")??throw new ArgumentException("请至少填写一名有效收件人。");
                target=Write(a,row,dest.FullName,"sample");note=row.Text;
            }
            if(target.EndsWith(".pdf"))return DocumentExtras.Preview(JsonSerializer.SerializeToElement(new{files=new[]{target},options=new{pages="1"}}));
            if(new FileInfo(target).Length>16000000)throw new ArgumentException("预览超过 16 MB，请先缩小尺寸。");
            string image="data:image/"+(target.EndsWith("png")?"png":"jpeg")+";base64,"+Convert.ToBase64String(File.ReadAllBytes(target));
            return new{note,pages=new[]{new{image,page=1}}};
        }finally{try{dest.Delete(true);}catch(IOException){}}
    }
}
