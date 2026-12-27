using System.Text;
using System.Text.Json;
namespace OfficeFlow;

internal static class Examples {
    static readonly Encoding Utf8=new UTF8Encoding(true);
    public static object Load(string data,string action){
        var baseDir=Directory.CreateDirectory(Path.Combine(data,"examples",action+"-"+Guid.NewGuid().ToString("N")[..8])).FullName;
        string Table(string n,string s){
            var p=Path.Combine(baseDir,n+".csv"); File.WriteAllText(p,s.Replace("\n","\r\n"),Utf8);return p;
        }
        string output=Path.Combine(baseDir,"处理结果");
        if(action=="notice"){
            var file=Table("培训名单","编号,姓名,单位,报到地点\n001,林知夏,教务处,一楼报告厅\n002,陈鸣,教学研究中心,西楼 206 室\n003,方圆,图书馆,");
            return new {files=new[]{file},output,template=Notifications.CreateDemoTemplate(baseDir),fix="补齐方圆的报到地点",example=baseDir};
        }
        if(action=="archive"){
            var folder=Directory.CreateDirectory(Path.Combine(baseDir,"材料")).FullName;
            string file=Table("报名名单","编号,姓名\n001,张华\n017,张华\n026,林悦");
            foreach(string id in new[]{"001","017","026"}){
                if(id!="017")Photo(Path.Combine(folder,id+"_照片.png"));
                foreach(string type in new[]{"申请表","证明"}){
                    Notifications.Render(new(){["编号"]=id},"演示"+type+"\n\n报名编号："+id,Path.Combine(folder,id+"_"+type+".pdf"),"builtin");
                }
            }
            File.Copy(Notifications.CreateDemoTemplate(baseDir),Path.Combine(folder,"026_申请表.docx"));
            return new {files=new[]{file},folder,output,fix="为 017 补交照片",example=baseDir};
        }
        if(action is "monthly" or "merge" or "compare"){
            var first=Table("一部月报","单据编号,部门,项目,金额\n0007,一部,交通费,1280.50\n0008,一部,办公费,219.50");
            var second=Table("二部月报","单据编号,部门,项目,金额\n0009,二部,退款,-80\n0010,二部,快递费,80\n0008,一部,办公费,220");
            return new {files=new[]{first,second},output,example=baseDir,fix="移除示例中的重复回件"};
        }
        throw new ArgumentException("此工具没有内置样例。");
    }
    static void Photo(string path)=>File.WriteAllBytes(path,Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="));
}
