using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using OfficeFlow;

// No Office, external test framework or NuGet package is required.
var root = Directory.CreateDirectory(Path.GetFullPath("batch-fixtures-" + Guid.NewGuid().ToString("N"))).FullName;
var run = 0;
var checks = 0;
string Csv(string name, string text)
{
    var file = Path.Combine(root, name + ".csv");
    File.WriteAllText(file, text);
    return file;
}
void Check(bool success, string message)
{
    if (!success) throw new Exception(message);
    checks++;
}
(string Stage, JsonElement[] Items) Apply(string action, string[] files, object? options = null, string folder = "")
{
    var stage = Directory.CreateDirectory(Path.Combine(root, "stage" + (++run))).FullName;
    var request = JsonSerializer.SerializeToElement(new { files, options, folder });
    var result = JsonSerializer.SerializeToElement(action is "zip" or "classify" or "rename" or "duplicates"
        ? FileTools.Run(action, request, stage) : Batches.Run(action, request, stage));
    var items = result.GetProperty("items").EnumerateArray().ToArray();
    foreach (var item in items)
    {
        var output = item.GetProperty("file").GetString()!;
        Check(output == "" || (!Path.IsPathRooted(output) && !output.Contains("..") && File.Exists(Path.Combine(stage, output))), "产物丢失或不是相对路径");
    }
    return (stage, items);
}
int WithState(JsonElement[] items, string state) => items.Count(x => x.GetProperty("state").GetString() == state);
string[][] Rows(string stage, string name) => Notifications.ReadTable(Path.Combine(stage, name));
string[][] Input(string path) => Notifications.ReadTable(path);

var costs = Csv("甲", "单据编号,部门,项目,金额\n0007,甲,差旅,\"1,280.50\"\n0008,甲,办公,219.50\n");
var returns = Csv("乙", "实付金额,单位,编号,摘要\n−80,乙,0009,退款\n80,乙,0010,快递\n");
var costsFile = "导入.xlsx";
var costGrid = Input(costs);
BatchWorkbook.Write(root, costsFile, costGrid[0], costGrid.Skip(1));
var inputXlsx = Path.Combine(root, costsFile);
var official = Apply("monthly", [inputXlsx, returns]);
Check(WithState(official.Items, "review") == 0, "合法月报不应产生待核");
var detail = Rows(official.Stage, "月报核对表.xlsx");
var total = Rows(official.Stage, "月报汇总-正式.xlsx");
Check(detail.Length == 5 && detail[1][0] == "0007" && detail[3][9] == "A2" && detail[4][0] == "0010", "前导零、行数或来源偏移");
Check(decimal.Parse(total[^1][5], System.Globalization.CultureInfo.InvariantCulture) == 1580m &&
      decimal.Parse(total[^1][6], System.Globalization.CultureInfo.InvariantCulture) == 80m &&
      decimal.Parse(total[^1][7], System.Globalization.CultureInfo.InvariantCulture) == 1500m, "月报净额错误");
var conflicted = Csv("冲突", "单据编号,金额\n0007,1000\n0008,219.50\n0009,=2*40\n0010,\"12,34\"\n0011,123.456\n0012,1.00\n7,2.00\n");
var draft = Apply("monthly", [costs, conflicted]);
Check(WithState(draft.Items, "review") == 7 && !File.Exists(Path.Combine(draft.Stage, "月报汇总-正式.xlsx")), "待核不能放行");
var draftAmounts = Rows(draft.Stage, "月报汇总-草稿.xlsx");
Check(decimal.Parse(draftAmounts[^1][7], System.Globalization.CultureInfo.InvariantCulture) == 3m, "有争议的行不应计入草稿");
using (var doc = ZipFile.OpenRead(Path.Combine(draft.Stage, "月报核对表.xlsx")))
using (var content = doc.GetEntry("xl/worksheets/sheet1.xml")!.Open())
{
    var xml = XDocument.Load(content);
    Check(!xml.Descendants().Any(e => e.Name.LocalName == "f"), "输入公式不得变成可执行公式");
}
var custom = Csv("自选", "号,本期,接受\n001,8,是\n002,7,否\n");
var filtered = Apply("monthly", [custom], new { idColumn = "号", amountColumn = "本期", rowFilter = new { column = "接受", op = "eq", value = "是" } });
Check(WithState(filtered.Items, "skipped") == 1 && Rows(filtered.Stage, "月报核对表.xlsx").Length == 2, "自选列或行筛选失败");

var roster = Csv("报名", "编号,姓名\n001,唐禾\n017,唐禾\n026,李苒\n");
var folder = Directory.CreateDirectory(Path.Combine(root, "附件")).FullName;
void Part(string name) => File.WriteAllText(Path.Combine(folder, name), "fixture: " + name);
foreach (var id in new[] { "001", "017", "026" })
{
    Part($"{id}_申请表.pdf");
    Part($"{id}_证明.pdf");
}
Part("001_唐禾_照片.png");
Part("026_照片.jpg");
Part("026_申请表.docx");
var original = Apply("archive", [roster], folder: folder);
Check(WithState(original.Items, "review") == 2 && Directory.GetFiles(original.Stage, "*.zip").Length == 1, "缺件、多件必须隔离");
var successName = "归档-001_唐禾.zip";
using (var zip = ZipFile.OpenRead(Path.Combine(original.Stage, successName)))
    Check(zip.Entries.Count == 3 && zip.Entries.All(e => e.Name.StartsWith("001_")), "同名串件");
Part("017_照片.jpg");
var rerun = Apply("archive", [roster], folder: folder);
Check(WithState(rerun.Items, "review") == 1 && Directory.GetFiles(rerun.Stage, "*.zip").Length == 2, "补交新增人员数量错误");
Check(File.ReadAllBytes(Path.Combine(original.Stage, successName)).SequenceEqual(File.ReadAllBytes(Path.Combine(rerun.Stage, successName))), "补交影响其他人员的产物");
var excluded = Apply("archive", [roster], new { row_filter = new { field = "编号", @operator = "eq", value = "001" } }, folder);
Check(WithState(excluded.Items, "skipped") == 2 && WithState(excluded.Items, "review") == 0, "未入选人员附件不应作为孤件");
var duplicate = Csv("重号", "ID,姓名\n001,唐禾\n001,陈星\n017,张三\n026,李苒\n");
var quarantine = Apply("archive", [duplicate], folder: folder);
Check(WithState(quarantine.Items, "review") == 3 && Directory.GetFiles(quarantine.Stage, "*.zip").Length == 1, "重复编号应阻止打包");
var newGrid = Csv("新表", "金额,单据编号,部门,项目\n219.50,0008,甲,办公\n10,0007,甲,差旅\n5,0009,甲,其他\n");
var joined = Apply("merge", [inputXlsx, newGrid]);
var combined = Rows(joined.Stage, "表格合并.xlsx");
Check(combined.Length == 6 && combined[3][0] == "0008" && combined[5][3] == "5", "错列或少行");
var compared = Apply("compare", [inputXlsx, newGrid]);
var diff = Rows(compared.Stage, "表格差异.xlsx");
Check(diff.Length == 3 && diff[1][1] == "修改" && diff[1][2] == "金额" && diff[2][1] == "新增", "按键比对错配");
var f1 = Path.Combine(root, "名单.txt");
var f2 = Path.Combine(folder, "名单.txt");
var f3 = Path.Combine(root, "信封");
File.WriteAllText(f1, "abc");
File.WriteAllText(f2, "def");
File.WriteAllText(f3, "abc");
var inputs = new[] { f1, f2, f3 };
var classified = Apply("classify", inputs);
Check(File.ReadAllText(Path.Combine(classified.Stage, "txt", "名单 (2).txt")) == "def" &&
    File.ReadAllText(Path.Combine(classified.Stage, "无扩展名", "信封")) == "abc", "文件分类冲突覆盖");
var renamed = Apply("rename", inputs, new { prefix = "证件" });
Check(File.ReadAllText(Path.Combine(renamed.Stage, "证件002.txt")) == "def" && File.Exists(f1), "顺序命名副本失败");
var checkDup = Apply("duplicates", inputs);
var duplicateRows = Rows(checkDup.Stage, "文件查重清单.xlsx");
Check(duplicateRows[1][0] == duplicateRows[3][0] && duplicateRows[2][0] == "唯一", "同名不同内容的文件不能合并");
var packed = Apply("zip", inputs);
using (var zip = ZipFile.OpenRead(Path.Combine(packed.Stage, "材料打包.zip")))
    Check(zip.Entries.Count == 3 && zip.GetEntry("名单 (2).txt") != null, "文件打包丢失重名文件");
try
{
    Apply("rename", inputs, new { prefix = "../越界" });
    Check(false, "非法文件名前缀被放行");
}
catch (InvalidDataException) { Check(!File.Exists(Path.Combine(root, "越界001.txt")), "发生越界写入"); }
Console.WriteLine($"{checks} checks passed. Fixtures: {root}");
if (args is ["--engine", var engine])
    PublishedBatches.Run(Path.GetFullPath(engine), root);
else if (args.Length != 0)
    throw new ArgumentException("Usage: BatchChecks [--engine path/to/OfficeFlow.Engine.exe]");
