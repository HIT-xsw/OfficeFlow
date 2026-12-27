using System.Text.Json;
namespace OfficeFlow;

internal static class Progress {
    static readonly string? Control=Environment.GetEnvironmentVariable("OFFICEFLOW_CONTROL");
    internal static Action<string,int,int>? OnReport;
    static long last;
    public static void Report(string step,int index,int total){
        if(string.IsNullOrEmpty(Control)){
            if(index==1||index==total)OnReport?.Invoke(step,index,total);
            return;
        }
        bool paused=false;
        while(File.Exists(Control)){
            string value;
            try{value=File.ReadAllText(Control);}catch(IOException){Thread.Sleep(50);continue;}
            if(value=="cancel")throw new OperationCanceledException("任务已停止。已提交的文件保留在输出目录，重新运行可复用已完成的文件。");
            if(value!="pause")break;
            if(!paused)Emit("已暂停",index,total);
            paused=true;Thread.Sleep(180);
        }
        if(paused||index==1||index==total||Environment.TickCount64-last>=160)Emit(step,index,total);
    }
    static void Emit(string step,int index,int total){
        last=Environment.TickCount64;OnReport?.Invoke(step,index,total);
        Console.Error.WriteLine("PROGRESS "+JsonSerializer.Serialize(new{step,index,total}));
    }
}
