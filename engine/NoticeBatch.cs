using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Security.Cryptography;

namespace OfficeFlow;
internal static class NoticeBatch {
    internal const string Body="报到通知书\n\n{{姓名}}  同志：\n\n欢迎参加本次培训，请携带个人有效证件，按时报到。\n\n所在单位：{{单位}}\n报到地点：{{报到地点}}\n\n如需调整，请提前联系会务组。\n\n培训会务组";
    internal static object Run(JsonElement a,string stage,string output,Journal journal) {
        var opts=a.J("options");
        var template=a.S("template");
        bool doc=template!="";
        if(doc&&!template.EndsWith(".docx",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("请选择 DOCX 模板。");
        if(!doc)template=opts.S("templateText",Body);
        var fields=doc?Notifications.GetText(template):template;
        var source=doc?Program.Hash(template):template;
        var inputPath=a.Inputs().FirstOrDefault()??throw new ArgumentException("请先选择名单。");
        string[][] data;
        string inputHash;
        // 在同一只读锁内取名单和摘要，防止读取期间文件被替换。
        using(var input=File.OpenRead(inputPath)){
            data=Notifications.ReadTable(inputPath);
            inputHash=Convert.ToHexString(SHA256.HashData(input));
        }
        if(data.Length<2)throw new ArgumentException("名单中需要有表头和数据。");
        var headers=data[0].Select(s=>s.Trim().TrimStart('\uFEFF')).ToArray();
        var all=headers.Where(h=>h.Length>0).ToArray();
        if(!all.Any()||all.Distinct().Count()!=all.Length)throw new ArgumentException("名单表头为空或含有重名列。");
        var engine=opts.S("engine","builtin");
        if(engine is not ("builtin" or "word" or "libreoffice"))throw new ArgumentException("未识别的导出方式。");
        var pattern=opts.S("namePattern","{{编号}}_{{姓名}}");
        bool both=opts.S("outputFormat")=="both";
        if(both&&!doc)throw new ArgumentException("同时生成 Word 副本时，请选择 DOCX 模板。");
        var marks=new Regex(@"\{\{\s*([^{}]+?)\s*\}\}");
        string[] Names(string s)=>marks.Matches(s).Select(m=>m.Groups[1].Value.Trim()).Distinct().ToArray();
        var required=Names(fields).Concat(Names(pattern)).Distinct().ToArray();
        var filter=opts.J("row_filter");
        var column=filter.S("field");
        var missing=required.Append(column).Where(s=>s.Length>0&&!all.Contains(s)).ToArray();
        if(missing.Length>0)throw new InvalidOperationException("名单缺少列，请修改模板或文件命名规则："+string.Join("、",missing));
        var items=new List<object>();
        var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int failed=0,success=0;
        var rows=new List<(Dictionary<string,string> map,string id,string label,int line,string rowId,bool editedId)>();
        var rowEdits=opts.J("rowEdits");
        for(int i=1;i<data.Length;i++){
            if(data[i].All(string.IsNullOrWhiteSpace))continue;
            var map=new Dictionary<string,string>();
            for(int j=0;j<headers.Length;j++)if(headers[j].Length>0)map[headers[j]]=(data[i].ElementAtOrDefault(j)??"").Trim();
            // 补填键绑定原始名单及行号。输出复用仍按实际行内容判断。
            var rowId=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new{inputPath,inputHash,line=i+1,source})));
            var edits=rowEdits.J(rowId);
            bool editedId=false;
            if(edits.ValueKind==JsonValueKind.Object){
                foreach(string k in required){
                    var replacement=edits.S(k).Trim();
                    if(map[k]!=""||replacement=="")continue;
                    map[k]=replacement;
                    if(k=="编号")editedId=true;
                }
            }
            var id=map.GetValueOrDefault("编号",(i+1).ToString());
            var label=map.GetValueOrDefault("姓名","第 "+(i+1)+" 行");
            rows.Add((map,id,label,i+1,rowId,editedId));
        }
        var duplicates=rows.Where(r=>r.id!="").GroupBy(r=>r.id,StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int current=0;
        foreach(var (row,key,label,line,rowId,editedId) in rows) {
            Progress.Report("检查并生成通知",++current,rows.Count);
            string file="";bool cached=false;
            try{
                if(column!=""){
                    string value=row[column],arg=filter.S("value");
                    if(value.StartsWith('='))throw new InvalidOperationException("筛选列为公式，请核实后转为值。");
                    bool accept=filter.S("operator") switch {"empty"=>value=="","not_empty"=>value!="","eq"=>value==arg,"ne"=>value!=arg,"contains"=>value.Contains(arg),_=>throw new ArgumentException("未知筛选条件。")};
                    if(!accept){items.Add(new{key,label,state="skipped",reason=$"第 {line} 行不匹配筛选条件",file});continue;}
                }
                if(duplicates.Contains(key)){
                    if(!editedId)throw new InvalidOperationException("编号重复，请确认人员身份。");
                    items.Add(new{key,label,state="review",reason=$"第 {line} 行 · 补填的编号重复，请重新填写。",file="",rowId,missing=new[]{"编号"}});
                    failed++;continue;
                }
                var empty=required.Where(k=>string.IsNullOrWhiteSpace(row[k])).ToArray();
                if(empty.Length>0){
                    items.Add(new{key,label,state="review",reason=$"第 {line} 行 · 缺少"+string.Join("、",empty),file="",rowId,missing=empty});
                    failed++;continue;
                }
                if(required.Any(k=>row[k].StartsWith('=')))throw new InvalidOperationException("包含未计算公式，请核实后转为值。");
                string baseName=Program.Safe(marks.Replace(pattern,m=>row[m.Groups[1].Value.Trim()]));
                var candidate=baseName+".pdf";
                if(!used.Add(candidate))throw new InvalidOperationException("导出文件名重复，请在命名规则中加入编号。");
                file=candidate;
                var fingerprint=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new {source,engine,file,row,version=1}))));
                var pdf=Path.Combine(stage,file);
                cached=journal.IsPrior(Path.Combine(output,file),fingerprint);
                if(!cached){
                    var warning=Notifications.Render(row,template,pdf,engine);
                    if(!string.IsNullOrWhiteSpace(warning)){
                        string preview=Path.Combine(stage,"待核对");Directory.CreateDirectory(preview);
                        if(File.Exists(pdf))File.Move(pdf,Path.Combine(preview,file));
                        failed++;items.Add(new{key,label,state="review",reason=warning,file=Path.Combine("待核对",file),sourceHash=fingerprint});continue;
                    }
                    if(!File.Exists(pdf))throw new IOException("没有生成有效的 PDF。");
                }
                if(both){
                    string extra=baseName+".docx";
                    var finalDoc=Path.Combine(output,extra);
                    if(!journal.IsPrior(finalDoc,fingerprint)){
                        Notifications.FillDocx(row,template,Path.Combine(stage,extra));
                        items.Add(new{key,label=label+" · Word",state="done",reason="",kind="report",file=extra,sourceHash=fingerprint});
                    }
                }
                items.Add(new{key,label,state="done",reason=cached?"已核对原输出":$"名单第 {line} 行",file,cached,sourceHash=fingerprint});success++;
            }catch(Exception ex){
                // Journal 只提交已登记的文件，失败暂存件由其统一清理，避免碰到重名行的有效文件。
                failed++;items.Add(new{key,label,state="review",reason=$"第 {line} 行 · {ex.Message}",file=""});
            }
        }
        if(items.Count==0)throw new ArgumentException("名单没有有效数据。");
        return new {items,summary=$"已检查 {rows.Count} 行名单 · {engine switch {"word"=>"Microsoft Word","libreoffice"=>"LibreOffice",_=>"内置排版"}} · {success} 份已排版，{failed} 份需核对"};
    }
}
