using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace OfficeFlow;

internal static class Program {
    static void Main(string[] args) {
        Console.InputEncoding = Console.OutputEncoding = new UTF8Encoding(false);
        try {
            if (args.Length != 1) throw new ArgumentException("需要指定本地工作目录。");
            var data = Path.GetFullPath(args[0]);
            Directory.CreateDirectory(data);
            SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());
            using var store = new Journal(data);
            string? line;
            while ((line=Console.ReadLine()) != null) {
                try {
                    using var request=JsonDocument.Parse(line);
                    var a = request.RootElement;
                    object result = a.S("op") switch {
                        "history"=>store.List(),
                        "events"=>store.Events(a.S("id"),a.J("after").TryNumber()),
                        "resume"=>store.Configuration(a.S("id")),
                        "forget"=>store.Forget(a.S("id")),
                        "pdfPreview"=>DocumentExtras.Preview(a),
                        "artPreview"=>Marking.Preview(a,data),
                        "previewUndo"=>store.Undo(a.S("id"),true),
                        "undo"=>store.Undo(a.S("id")),
                        "example"=>Examples.Load(data,a.S("action")),
                        "table"=>new {rows=Notifications.ReadTable(a.S("path")).Take(15)},
                        "run"=>store.Run(a),
                        _=>throw new ArgumentException("未知操作。")
                    };
                    Reply(new {ok=true,result});
                } catch(Exception ex) { Reply(new {ok=false,error=ex.Message}); }
            }
        } catch (Exception ex) {Reply(new {ok=false,error=ex.Message});}
    }
    static void Reply(object message)=>Console.WriteLine(JsonSerializer.Serialize(message));
    internal static int TryNumber(this JsonElement n)=>n.ValueKind==JsonValueKind.Number&&n.TryGetInt32(out var v)?v:0;
    internal static string S(this JsonElement e,string k,string fallback="") =>
        e.ValueKind==JsonValueKind.Object && e.TryGetProperty(k,out var a) && a.ValueKind==JsonValueKind.String ? a.GetString()??fallback:fallback;
    internal static JsonElement J(this JsonElement e,string k) => e.ValueKind==JsonValueKind.Object && e.TryGetProperty(k,out var x)? x:default;
    internal static string[] Inputs(this JsonElement a)=>a.J("files").ValueKind==JsonValueKind.Array?a.J("files").EnumerateArray().Select(x=>Path.GetFullPath(x.GetString()!)).ToArray():[];
    internal static string Hash(string path) {
        using var f=File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(f));
    }
    internal static string Safe(string name) {
        var s=string.Concat(name.Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'_':c)).Trim().TrimEnd('.');
        if(string.IsNullOrWhiteSpace(s)||s.Length>150||Regex.IsMatch(s,@"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(\.|$)",RegexOptions.IgnoreCase))
            throw new InvalidOperationException("输出名称为空、过长或为保留名称。");
        return s;
    }
}

internal sealed partial class Journal : IDisposable {
    readonly SqliteConnection db;
    public Journal(string home) {
        db=new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=Path.Combine(home,"batches.sqlite"),Pooling=false}.ToString());
        db.Open();
        Exec("""
            PRAGMA synchronous=FULL;
            PRAGMA secure_delete=ON;
            CREATE TABLE IF NOT EXISTS plans(id TEXT PRIMARY KEY,requestKey TEXT UNIQUE, config TEXT);
            CREATE TABLE IF NOT EXISTS events(seq INTEGER PRIMARY KEY AUTOINCREMENT, id TEXT, data TEXT);
            CREATE INDEX IF NOT EXISTS batch_events ON events(id,seq);
            CREATE TABLE IF NOT EXISTS batch(id TEXT PRIMARY KEY, payload TEXT);
            CREATE TABLE IF NOT EXISTS write_log(id TEXT, target TEXT COLLATE NOCASE, tmp TEXT, digest TEXT, state TEXT, source TEXT, PRIMARY KEY(id,target));
            CREATE INDEX IF NOT EXISTS writes_by_path ON write_log(target);
            """);
        Recover();
    }
    public void Dispose()=>db.Dispose();
    SqliteCommand Cmd(string sql,params string[] values) {
        var c=db.CreateCommand(); c.CommandText=sql;
        for(int i=0;i<values.Length;i++)c.Parameters.AddWithValue("$p"+i,values[i]);
        return c;
    }
    void Exec(string sql,params string[] values){using var c=Cmd(sql,values);c.ExecuteNonQuery();}
    List<string[]> Rows(string sql,params string[] values) {
        using var c=Cmd(sql,values);using var r=c.ExecuteReader();var data=new List<string[]>();
        while(r.Read())data.Add(Enumerable.Range(0,r.FieldCount).Select(r.GetString).ToArray());
        return data;
    }
    void Save(JsonObject batch)=>Exec("INSERT OR REPLACE INTO batch VALUES($p0,$p1)",batch["id"]!.ToString(),batch.ToJsonString());
    internal object List()=>Rows("SELECT payload FROM batch ORDER BY rowid DESC LIMIT 80").Select(r=>JsonNode.Parse(r[0])).ToArray();
    void Recover(){
        foreach(var row in Rows("SELECT id,target,tmp,digest FROM write_log WHERE state='pending'")){
            string state="blocked";
            try {
                if(File.Exists(row[1])&&!File.Exists(row[2])&&Program.Hash(row[1])==row[3]) state="written";
                if(!File.Exists(row[1]) && File.Exists(row[2]) &&
                    Rows("SELECT payload FROM batch WHERE id=$p0",row[0]).Any(b=>JsonNode.Parse(b[0])?["status"]?.ToString()=="running") &&
                    Program.Hash(row[2])==row[3]){
                    EnsureDirectory(Path.GetDirectoryName(row[1])!);
                    File.Move(row[2],row[1],false);
                    state="written";
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}
            Exec("UPDATE write_log SET state=$p0 WHERE id=$p1 AND target=$p2",state,row[0],row[1]);
        }
        foreach(var x in Rows("SELECT payload FROM batch WHERE payload LIKE '%\"status\":\"running\"%'")) {
            var j=JsonNode.Parse(x[0])!.AsObject();
            j["status"]="interrupted";
            j["summary"]="上次运行中断，已核对写入记录。请检查输出后重新运行，已完成的文件将保留。";
            Reconcile(j);Record(j["id"]!.ToString(),"interrupted");
            Save(j);
        }
    }
    void Reconcile(JsonObject job) {
        var written=Rows("SELECT target FROM write_log WHERE id=$p0 AND state='written'",job["id"]!.ToString())
            .Select(r=>r[0]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var dir=job["output"]!.ToString();
        int reused=0;
        foreach(var item in job["items"]!.AsArray().OfType<JsonObject>()) {
            var name=item["file"]?.ToString();
            if(string.IsNullOrEmpty(name))continue;
            var path=Path.GetFullPath(Path.Combine(dir,name));
            if(written.Contains(path))continue;
            if((item["cached"]?.GetValue<bool>()==true || item["unchanged"]?.GetValue<bool>()==true) && File.Exists(path)) {
                if(item["state"]?.ToString()!="review")reused++;
                continue;
            }
            item["state"]="review";item["file"]="";item["reason"]="尚未写入，请重新运行。";
        }
        int previews=job["action"]!.ToString()=="notice"?written.Count(p=>Path.GetRelativePath(dir,p).StartsWith("待核对"+Path.DirectorySeparatorChar)):0;
        job["added"]=written.Count-previews;job["previews"]=previews;job["canUndo"]=written.Count>0;job["reused"]=reused;
    }
    HashSet<string> SharedFiles(JsonObject job) {
        var all=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var row in Rows("SELECT payload FROM batch WHERE id!=$p0",job["id"]!.ToString())){
            var later=JsonNode.Parse(row[0])!.AsObject();
            if(later["status"]?.ToString()=="undone" ||
               DateTimeOffset.Parse(later["created"]!.ToString())<=DateTimeOffset.Parse(job["created"]!.ToString())||
               !string.Equals(later["output"]?.ToString(),job["output"]?.ToString(),StringComparison.OrdinalIgnoreCase))continue;
            foreach(var item in later["items"]!.AsArray().OfType<JsonObject>())
                if((item["cached"]?.GetValue<bool>()==true||item["unchanged"]?.GetValue<bool>()==true)&&item["file"] is JsonNode name)
                    all.Add(Path.GetFullPath(Path.Combine(job["output"]!.ToString(),name.ToString())));
        }
        return all;
    }
    internal object Undo(string id,bool preview=false) {
        var raw=Rows("SELECT payload FROM batch WHERE id=$p0",id).SingleOrDefault()??throw new ArgumentException("未找到该批次。");
        var j=JsonNode.Parse(raw[0])!.AsObject();
        int removed=0;var kept=new List<string>();var files=new List<string>();var shared=SharedFiles(j);
        foreach(var x in Rows("SELECT target,digest FROM write_log WHERE id=$p0 AND state='written'",id)){
            var file=x[0];var state="gone";
            try{
                if(File.Exists(file)){
                    if(shared.Contains(file)||(File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0 || Program.Hash(file)!=x[1]){
                        kept.Add(Path.GetFileName(file)); continue;
                    }
                    if(preview){files.Add(Path.GetRelativePath(j["output"]!.ToString(),file));continue;}
                    var recycle=Path.Combine(Path.GetDirectoryName(file)!,".officeflow-undo",id);
                    EnsureDirectory(recycle);
                    File.Move(file,Path.Combine(recycle,Path.GetFileName(file)),false);
                    removed++;state="withdrawn";
                }
                if(!preview)Exec("UPDATE write_log SET state=$p0 WHERE id=$p1 AND target=$p2",state,id,file);
            }catch(Exception){kept.Add(Path.GetFileName(file));}
        }
        if(preview)return new{files,kept};
        j["summary"]=$"已移回 {removed} 份到 .officeflow-undo 子目录，保留 {kept.Count} 份已改动、占用或被后续批次复用的文件。";
        j["status"]="undone"; j["kept"]=JsonSerializer.SerializeToNode(kept);Save(j);return j;
    }
    static void EnsureDirectory(string path){
        var entry=Directory.CreateDirectory(path);
        for(var d=entry;d!=null;d=d.Parent) if((d.Attributes&FileAttributes.ReparsePoint)!=0)
            throw new IOException("输出位置包含目录链接，请改用普通本地目录。");
    }
    internal bool IsPrior(string path,string source) {
        if(!File.Exists(path))return false;
        var r=Rows("SELECT digest FROM write_log WHERE state='written' AND target=$p0 AND source=$p1 ORDER BY rowid DESC LIMIT 1",path,source);
        return r.Count>0&&r[0][0]==Program.Hash(path);
    }
    string? PriorReport(string target,string hash){
        var folder=Path.GetDirectoryName(target);
        var name=Path.GetFileNameWithoutExtension(target);
        var ext=Path.GetExtension(target);
        foreach(var result in Rows("SELECT target,id FROM write_log WHERE digest=$p0 AND state='written' ORDER BY rowid DESC",hash)){
            string earlier=result[0];
            if(!string.Equals(Path.GetDirectoryName(earlier),folder,StringComparison.OrdinalIgnoreCase))continue;
            if(!string.Equals(Path.GetFileName(earlier),name+"_"+result[1][..6]+ext,StringComparison.OrdinalIgnoreCase))continue;
            if(File.Exists(earlier)&&Program.Hash(earlier)==hash)return earlier;
        }
        return null;
    }
    internal object Run(JsonElement a){
        string id=Guid.NewGuid().ToString("N"),action=a.S("action");
        if(string.IsNullOrWhiteSpace(a.S("output")))throw new ArgumentException("请先选择结果文件夹。");
        var output=Path.GetFullPath(a.S("output"));
        var key=a.S("requestId");
        if(key!="" && Rows("SELECT batch.payload FROM plans JOIN batch ON batch.id=plans.id WHERE requestKey=$p0",key).FirstOrDefault() is string[] prior)
            return JsonNode.Parse(prior[0])!;
        if(key=="")key=id;
        if(!Regex.IsMatch(key,"^[0-9A-Za-z_-]{1,110}$"))throw new ArgumentException("任务编号格式不正确。");
        string stage=Path.Combine(output,".officeflow-"+id);
        var job=new JsonObject {["id"]=id,["action"]=action,["output"]=output,["created"]=DateTimeOffset.Now.ToString("O"),["status"]="running",["items"]=new JsonArray()};
        job["restorable"]=true;job["requestId"]=key;job["phase"]=a.S("phase");
        Exec("BEGIN IMMEDIATE");
        try{Save(job);Exec("INSERT INTO plans VALUES($p0,$p1,$p2)",id,key,a.GetRawText());Record(id,"started");Exec("COMMIT");}
        catch{Exec("ROLLBACK");throw;}
        Progress.OnReport=(step,index,total)=>Record(id,"running",step,index,total);
        int count=0,unchanged=0;
        bool clean=false;
        try{
            EnsureDirectory(output);
            EnsureDirectory(stage);
            clean=true;Crash("after-plan");
            object result=action switch {
                "notice"=>NoticeBatch.Run(a,stage,output,this),
                "monthly" or "archive" or "compare" or "merge" or "sheetSplit" or "sheetClean" or "sheetCheck"=>Batches.Run(action,a,stage),
                "invoice"=>Invoices.Run(action,a,stage),
                "wordStyle" or "wordCheck" or "pptMerge" or "pptSplit" or "pptFont" or "pptImages" or "pptLong" or "pdfRotate" or "officeUpgrade"=>DocumentExtras.Run(action,a,stage),
                "recipientMark" or "pdfWatermark" or "imageWatermark"=>Marking.Run(a,stage),
                "rename" or "classify" or "duplicates" or "zip" or "groupZip"=>FileTools.Run(action,a,stage),
                "pdfPpt"=>SlideExport.Run(action,a,stage),
                "pdfMerge" or "pdfSplit" or "imagesPdf" or "officePdf" or "pdfPages" or "pdfCompress"=>PdfTools.Run(action,a,stage),
                "ocr" or "pdfWord" or "pdfExcel" or "pdfImages"=>Vision.Run(action,a,stage),
                _=>Tools.Run(action,a,stage)
            };
            Crash("after-stage");
            Progress.Report("检查输出",1,1);
            var body=JsonSerializer.SerializeToNode(result)!.AsObject();
            var items=body["items"]!.AsArray();
            body.Remove("items");
            job["items"]=items;job["summary"]=body["summary"]?.ToString();
            Save(job);
            var outputs=items.OfType<JsonObject>().Where(x=>!string.IsNullOrEmpty(x["file"]?.ToString())&&x["cached"]?.GetValue<bool>()!=true)
                .GroupBy(x=>x["file"]!.ToString(),StringComparer.OrdinalIgnoreCase).ToArray();
            int written=0;
            foreach(var group in outputs){
                string name=group.Key;
                if(Path.IsPathRooted(name)||name.Replace('\\','/').Split('/').Any(x=>x is "." or ".." or ""))throw new IOException("异常输出路径。");
                var f=Path.GetFullPath(Path.Combine(stage,name));
                var item=group.First();
                bool isPreview=item["state"]?.ToString()=="review"&&action=="notice";
                if(!File.Exists(f))throw new IOException("缺少预定的输出文件："+name);
                Progress.Report("写入结果",++written,outputs.Length);
                var target=Path.GetFullPath(Path.Combine(output,name));
                if(Path.GetRelativePath(output,target).StartsWith(".."+Path.DirectorySeparatorChar,StringComparison.Ordinal) ||
                    File.GetAttributes(f).HasFlag(FileAttributes.ReparsePoint))throw new IOException("异常输出路径。");
                var hash=Program.Hash(f);var src=item?["sourceHash"]?.ToString()??hash;
                if(File.Exists(target)){
                    if(Program.Hash(target)==hash||IsPrior(target,src)||Tools.SameArchive(f,target)){if(!isPreview)unchanged++;if(item!=null)item["unchanged"]=true;continue;}
                    if(item?["kind"]?.ToString()=="report" || name.EndsWith(".xlsx",StringComparison.OrdinalIgnoreCase)||name.EndsWith(".csv",StringComparison.OrdinalIgnoreCase)){
                        var prev=PriorReport(target,hash);
                        if(prev!=null){
                            if(item!=null){item["file"]=Path.GetRelativePath(output,prev);item["unchanged"]=true;}
                            unchanged++;continue;
                        }
                        target=Path.Combine(Path.GetDirectoryName(target)!,Path.GetFileNameWithoutExtension(name)+"_"+id[..6]+Path.GetExtension(name));
                        if(item!=null)item["file"]=Path.GetRelativePath(output,target);
                    }else{
                        if(item==null){item=new JsonObject{["key"]=name,["label"]=name};items.Add(item);}
                        item["state"]="review";item["reason"]="目标已有不同内容，已保留旧文件。请换输出目录再运行。";item["file"]="";
                        continue;
                    }
                }
                EnsureDirectory(Path.GetDirectoryName(target)!);
                Exec("INSERT INTO write_log VALUES($p0,$p1,$p2,$p3,'pending',$p4)",id,target,f,hash,src);
                clean=false;Crash("after-intent");File.Move(f,target,false);
                if(Environment.GetEnvironmentVariable("OFFICEFLOW_TEST_CRASH")=="after-move"&&Environment.GetEnvironmentVariable("OFFICEFLOW_TEST_MODE")=="1")Environment.Exit(77);
                Exec("UPDATE write_log SET state='written' WHERE id=$p0 AND target=$p1",id,target);
                Crash("after-written");clean=true;if(!isPreview)count++;
            }
            unchanged+=items.OfType<JsonObject>().Count(i=>i["cached"]?.GetValue<bool>()==true);
            job["status"]=items.OfType<JsonObject>().Any(i=>i["state"]?.ToString()=="review")?"review":"done";
            job["added"]=count;job["reused"]=unchanged;
            job["previews"]=action=="notice"?items.OfType<JsonObject>().Count(x=>x["state"]?.ToString()=="review"&&!string.IsNullOrEmpty(x["file"]?.ToString())):0;
            job["canUndo"]=Rows("SELECT target FROM write_log WHERE id=$p0 AND state='written'",id).Count>0;
            Record(id,job["status"]!.ToString());Save(job);return job;
        }catch(Exception ex){
            job["status"]=ex is OperationCanceledException?"interrupted":"failed";job["summary"]=ex.Message;Reconcile(job);Record(id,job["status"]!.ToString());Save(job);throw;
        }finally{
            Progress.OnReport=null;
            if(clean&&Directory.Exists(stage)){
                try{Directory.Delete(stage,true);}catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
    }
}
