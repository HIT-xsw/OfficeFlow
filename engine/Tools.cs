using System.IO.Compression;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using System.Security.Cryptography;
namespace OfficeFlow;

internal static class Tools {
    internal static bool SameArchive(string src,string dest) {
        if(!Path.GetExtension(src).Equals(".zip",StringComparison.OrdinalIgnoreCase))return false;
        try {
            using var a=ZipFile.OpenRead(src);using var b=ZipFile.OpenRead(dest);
            if (a.Entries.Count!=b.Entries.Count)return false;
            foreach(var e in a.Entries){
                var item=b.GetEntry(e.FullName);if(item==null||item.Length!=e.Length||item.Length>512L*1024*1024)return false;
                using var x=e.Open();using var y=item.Open();
                if(!SHA256.HashData(x).SequenceEqual(SHA256.HashData(y)))return false;
            }
            return true;
        }catch{return false;}
    }
    internal static object Run(string action,JsonElement a,string stage){
        var options=a.J("options");var files=a.Inputs();
        if(files.Length==0)throw new ArgumentException("请先选择文件。");
        if(action=="invoice")return Invoice(files,stage);
        var items=new List<object>();
        foreach(var file in files){
            var label=Path.GetFileName(file);var key=(items.Count+1).ToString();
            string name=Program.Safe(Path.GetFileNameWithoutExtension(file));
            string ext=Path.GetExtension(file).ToLowerInvariant();
            string outname=key.PadLeft(3,'0')+"_"+name;
            var path=Path.Combine(stage,outname);
            try{
                string tip="";
                switch(action){
                    case "photo":case "resize":case "imageWatermark":
                        if(ext is not (".jpg" or ".png" or ".jpeg" or ".bmp"))throw new ArgumentException("请选择 JPG、PNG 或 BMP 图片。");
                        path+=action=="photo"||options.S("format")!="png"?".jpg":".png";
                        tip=ProcessImage(action,file,path,options);
                        break;
                    case "replace":
                        if(ext is not (".docx" or ".pptx"))throw new ArgumentException("需要 DOCX 或 PPTX 文档。");
                        path+=ext;tip=Replace(file,path,options.S("search"),options.S("replacement"));
                        break;
                    case "pptText":
                        if(ext!=".pptx")throw new ArgumentException("请使用 PPTX 文件。");
                        path+=".txt";
                        using(var z=ZipFile.OpenRead(file)){
                            var contents=z.Entries.Where(e=>Regex.IsMatch(e.FullName,@"^ppt/slides/slide\d+\.xml$"))
                            .OrderBy(e=>int.Parse(Regex.Match(e.FullName,@"(\d+)\.xml").Groups[1].Value))
                            .Select((e,i)=>{using var stream=e.Open();var d=XDocument.Load(stream);return $"第 {i+1} 张 · {e.Name}\n"+string.Join("\n",d.Descendants().Where(x=>x.Name.LocalName=="p").Select(p=>p.Value));});
                            File.WriteAllText(path,string.Join("\n\n",contents),new UTF8Encoding(true));
                        }
                        break;
                    case "pptAssets":
                        if(ext!=".pptx")throw new ArgumentException("请使用 PPTX 文件。");
                        path+=".zip";
                        using(var z=ZipFile.OpenRead(file))
                        using(var dest=ZipFile.Open(path,ZipArchiveMode.Create)){
                            int n=0;
                            foreach(var e in z.Entries.Where(e=>e.FullName.StartsWith("ppt/media/")&&Regex.IsMatch(e.Name,@"\.(jpe?g|png|gif|bmp|webp|tiff?|emf|wmf)$",RegexOptions.IgnoreCase))){
                                if(e.Length>100_000_000)throw new IOException("单张素材过大。");
                                using var stream=e.Open();using var target=dest.CreateEntry($"{++n:D3}_"+Program.Safe(e.Name)).Open();stream.CopyTo(target);
                            }
                            if(n==0)throw new InvalidOperationException("没有找到可提取的位图。");
                            tip=$"提取 {n} 份素材";
                        }
                        break;
                    default:throw new ArgumentException("无法识别的任务。");
                }
                items.Add(new{key,label,state=tip.StartsWith("核对")?"review":"done",reason=tip,file=Path.GetFileName(path)});
            }catch(Exception ex){
                if(File.Exists(path))File.Delete(path);
                items.Add(new{key,label,state="review",reason=ex.Message,file=""});
            }
        }
        return new{items,summary=$"已检查 {files.Length} 个文件，原件保留。"};
    }
    static string ProcessImage(string action,string source,string output,JsonElement options){
        var script=Path.Combine(AppContext.BaseDirectory,"Workers","Image","Image.ps1");
        var ps=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"WindowsPowerShell","v1.0","powershell.exe")){
            CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,
            StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        foreach(string arg in new[]{"-NoProfile","-NonInteractive","-File",script})ps.ArgumentList.Add(arg);
        ps.Environment["OFFICEFLOW_IMAGE"]=JsonSerializer.Serialize(new{source,output,action,options});
        using var proc=Process.Start(ps)!;
        var std=proc.StandardOutput.ReadToEndAsync();var err=proc.StandardError.ReadToEndAsync();
        if(!proc.WaitForExit(45000)){proc.Kill(true);throw new TimeoutException("图片处理超时。");}
        if(proc.ExitCode!=0||!File.Exists(output))throw new IOException("图片处理失败。"+err.Result.Trim()[..Math.Min(err.Result.Trim().Length,180)]);
        return std.Result.Trim().Replace("SIZE ","核对文件大小 · ");
    }
    static string Replace(string input,string output,string find,string replace) {
        if(string.IsNullOrEmpty(find)||find.Length>2048)throw new ArgumentException("请填写查找内容。");
        using var z=ZipFile.OpenRead(input);using var dest=ZipFile.Open(output,ZipArchiveMode.Create);
        int n=0;
        foreach(var e in z.Entries){
            if(e.Length>150_000_000||e.FullName.Contains("vbaProject",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("跳过含宏或过大的文档。");
            using var ins=e.Open();using var outs=dest.CreateEntry(e.FullName).Open();
            if(!Regex.IsMatch(e.FullName,@"^(word/(document|header\d+|footer\d+)|ppt/slides/slide\d+)\.xml$")){
                ins.CopyTo(outs);continue;
            }
            var doc=XDocument.Load(ins,LoadOptions.PreserveWhitespace);
            foreach(var p in doc.Descendants().Where(x=>x.Name.LocalName=="p")){
                var spans=p.Descendants().Where(x=>x.Name.LocalName=="t"&&x.Ancestors().FirstOrDefault(y=>y.Name.LocalName=="p")==p).ToArray();
                var text=string.Concat(spans.Select(x=>x.Value));if(text.Length==0)continue;
                var offsets=new List<(int i,int pos)>();
                for(int i=0;i<spans.Length;i++)for(int j=0;j<spans[i].Value.Length;j++)offsets.Add((i,j));
                var idxs=new List<int>();
                for(int idx=text.IndexOf(find,StringComparison.Ordinal);idx>=0;idx=text.IndexOf(find,idx+find.Length,StringComparison.Ordinal))idxs.Add(idx);
                foreach(int idx in idxs.AsEnumerable().Reverse()){
                    var a=offsets[idx];var b=offsets[idx+find.Length-1];n++;
                    var prefix=spans[a.i].Value[..a.pos];var suffix=spans[b.i].Value[(b.pos+1)..];
                    spans[a.i].Value=prefix+replace+(a.i==b.i?suffix:"");
                    if(b.i!=a.i)spans[b.i].Value=suffix;
                    for(int j=a.i+1;j<b.i;j++)spans[j].Value="";
                }
            }
            doc.Save(outs,SaveOptions.DisableFormatting);
        }
        if(n==0)throw new InvalidDataException("未找到匹配文字，未创建副本。");
        return $"替换 {n} 处，请预览排版";
    }
    static object Invoice(string[] files,string stage) {
        var items=new List<object>();var records=new List<(string name,string no,string amount,string date)>();
        foreach(var file in files){
            string name=Path.GetFileName(file);
            try {
                string s;
                if(file.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase)){
                    using var doc=UglyToad.PdfPig.PdfDocument.Open(file);
                    s=string.Join(" ",doc.GetPages().Select(p=>p.Text));
                }else if(file.EndsWith(".xml",StringComparison.OrdinalIgnoreCase)){
                    var xml=XDocument.Load(file);s=string.Join(" ",xml.Descendants().Where(x=>!x.HasElements).Select(x=>x.Name.LocalName+":"+x.Value));
                }else if(file.EndsWith(".ofd",StringComparison.OrdinalIgnoreCase)){
                    using var z=ZipFile.OpenRead(file);
                    var lines=new List<string>();
                    foreach(var e in z.Entries.Where(v=>v.FullName.EndsWith(".xml",StringComparison.OrdinalIgnoreCase)&&v.Length<10_000_000).Take(64)){
                        using var f=e.Open();var d=XDocument.Load(f);
                        lines.AddRange(d.Descendants().Where(x=>!x.HasElements).Select(x=>x.Name.LocalName=="TextCode"?x.Value:x.Name.LocalName+":"+x.Value));
                    }
                    s=string.Join(" ",lines);
                } else throw new InvalidDataException("请选择 XML、OFD 或文本型 PDF 发票。");
                s=Regex.Replace(s,@"\s+","");
                string Get(string pat)=>Regex.Match(s,pat,RegexOptions.IgnoreCase).Groups[1].Value;
                string no=Get(@"(?:发票号码|发票号|InvoiceNumber|InvoiceNo|DigitalInvoiceNumber)[:：]?([0-9]{20}|[0-9]{8})");
                string day=Get(@"(?:开票日期|IssueTime|InvoiceDate|IssueDate)[:：]?(\d{4}[年/-]?\d{2}[月/-]?\d{2}日?)");
                string amount=Get(@"(?:小写[）)]?|TotalTax-includedAmount|TotalTaxIncludedAmount|TotalAmountWithTax|TaxInclusiveTotalAmount)[:：]?[¥￥]?([-]?[0-9,]+\.\d{2})").Replace(",","");
                records.Add((name,no,amount,day));
            }catch(Exception ex){items.Add(new{key=name,label=name,state="review",reason=ex.Message,file=""});}
        }
        var rows=new List<object?[]>();
        foreach(var group in records.GroupBy(r=>r.no.Length==20?r.no:"file:"+r.name+Guid.NewGuid())){
            var v=group.First();decimal total=0;
            bool ok=v.no.Length==20&&v.date!=""&&group.All(o=>o.amount==v.amount&&o.date==v.date)&&decimal.TryParse(v.amount,System.Globalization.NumberStyles.Number,System.Globalization.CultureInfo.InvariantCulture,out total)&&total>=0;
            var status=ok?"候选记录，待对照原票":"字段缺失、红字或同票冲突，暂不合计";
            string sources=string.Join("、",group.Select(x=>x.name));
            rows.Add([v.no,v.date,ok?(object)total:null,sources,status]);
            items.Add(new{key=v.no,label=sources,state="review",reason=status,file=""});
        }
        string fn="发票候选台账.xlsx";BatchWorkbook.Write(stage,fn,["发票号码","开票日期","价税合计（候选）","来源文件","核对提示"],rows);
        items.Add(new{key="report",kind="report",label=fn,state="done",reason="仅供核对",file=fn});
        return new {items,summary="本地提取候选字段，同号数电票合并列示。需逐票核对，不提供验真。"};
    }
}
