using System.Text.Json;
using System.Text.Json.Nodes;
namespace OfficeFlow;

internal sealed partial class Journal
{
    static void Crash(string point) {
        if(Environment.GetEnvironmentVariable("OFFICEFLOW_TEST_MODE")=="1" &&
           Environment.GetEnvironmentVariable("OFFICEFLOW_TEST_CRASH")==point) Environment.Exit(77);
    }

    void Record(string id,string status,string step="",int index=0,int total=0) {
        Exec("INSERT INTO events(id,data) VALUES($p0,$p1)",id,
            JsonSerializer.Serialize(new{status,step,index,total,at=DateTimeOffset.UtcNow}));
    }

    internal object Events(string id,int after) =>
        Rows("SELECT CAST(seq AS TEXT),data FROM events WHERE id=$p0 AND seq>CAST($p1 AS INTEGER) ORDER BY seq LIMIT 1000",id,after.ToString())
        .Select(r => new {id,seq=long.Parse(r[0]),data=JsonNode.Parse(r[1])}).ToArray();

    internal object Configuration(string id) {
        var line=Rows("SELECT config FROM plans WHERE id=$p0",id).FirstOrDefault();
        if(line==null) throw new InvalidOperationException("此记录没有可用的参数快照。");
        return JsonNode.Parse(line[0])!;
    }

    internal object Forget(string id) {
        if(Rows("SELECT id FROM batch WHERE id=$p0",id).Count==0)
            throw new InvalidOperationException("未找到记录。");
        Exec("BEGIN IMMEDIATE");
        try{
            Exec("DELETE FROM plans WHERE id=$p0",id);
            Exec("DELETE FROM events WHERE id=$p0",id);
            Exec("DELETE FROM write_log WHERE id=$p0",id);
            Exec("DELETE FROM batch WHERE id=$p0",id);
            Exec("COMMIT");
        }catch{Exec("ROLLBACK");throw;}
        return new {removed=true};
    }
}
