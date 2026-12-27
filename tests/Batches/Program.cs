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
    var result = JsonSerializer.SerializeToElement(action is "zip" or "classify" or "rename" or "duplicates" or "groupZip"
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
var units = Csv("分部", "报名编号,姓名,部门\n001,唐禾,甲组\n017,唐禾,甲组\n026,李苒,乙组\n");
var packedUnits = Apply("archive", [units], new { packBy = "department" }, folder);
using (var zip = ZipFile.OpenRead(Path.Combine(packedUnits.Stage, "归档-部门-甲组.zip")))
    Check(zip.Entries.Count == 2 && zip.GetEntry("归档-017_唐禾.zip") != null &&
        !File.Exists(Path.Combine(packedUnits.Stage, "归档-部门-乙组.zip")), "部门包漏人或收入待核附件");
var dirty = Csv("脏表", "编号,姓名,部门\n0007, 阿 海 ,一组\n,,\n7,，,二组\n0007,,一组\n003,周, \n");
var check = Apply("sheetCheck", [dirty], new { requiredColumns = "姓名，部门" });
var checkedRows = Rows(check.Stage, "查漏查重清单.xlsx");
Check(checkedRows.Length == 5 && checkedRows[2][1] == "通过" && WithState(check.Items, "review") == 3, "错误合并文本编号或漏检空字段");
var split = Apply("sheetSplit", [dirty], new { groupColumn = "部门" });
Check(Directory.GetFiles(split.Stage, "*.xlsx").Length == 2 && WithState(split.Items, "review") == 1 &&
    Rows(split.Stage, "拆分-0001-一组.xlsx").Length == 3, "按列拆分误收缺失部门");
var chunks = Apply("sheetSplit", [dirty], new { rowsPerFile = 3 });
Check(Rows(chunks.Stage, "拆分-0002-第2份.xlsx").Length == 2, "按行拆分漏尾行或标题");
var clean = Apply("sheetClean", [dirty]);
var cleanedRows = Rows(clean.Stage, "清理-001-脏表.xlsx");
Check(cleanedRows.Length == 5 && cleanedRows[1][1] == "阿 海" && cleanedRows[1][0] == "0007", "清理空行或空格时改变了文本内部内容");
BatchWorkbook.Write(root, "含公式.xlsx", ["编号", "金额"], [new object?[]{" 0007 ", 5}, new object?[]{null, null}, new object?[]{"0008", 10}]);
var formulas = Path.Combine(root, "含公式.xlsx");
var compact = Apply("sheetClean", [formulas]);
Check(Rows(compact.Stage, "清理-001-含公式.xlsx").Length == 3, "简单工作表空行未清理");
using (var zip = ZipFile.Open(formulas, ZipArchiveMode.Update))
{
    var entry = zip.GetEntry("xl/worksheets/sheet1.xml")!;
    using var stream = entry.Open();
    var doc = XDocument.Load(stream);
    var cell = doc.Descendants().Single(c => (string?)c.Attribute("r") == "B4");
    cell.AddFirst(new XElement(cell.Name.Namespace + "f", "B2*2"));
    stream.Position = 0;
    stream.SetLength(0);
    doc.Save(stream);
}
var keep = Apply("sheetClean", [formulas]);
var guarded = Rows(keep.Stage, "清理-001-含公式.xlsx");
Check(guarded.Length == 4 && guarded[3][1] == "=B2*2" && guarded[1][0] == "0007" &&
    WithState(keep.Items, "review") == 1, "公式或引用行被更改、未提示重算");
var compareFormula = Apply("compare", [formulas, Csv("变化", "编号,金额\n0007,5\n0008,10\n")]);
Check(Rows(compareFormula.Stage, "表格差异.xlsx")[1][1] == "公式被替换" &&
    WithState(compareFormula.Items, "review") > 0, "公式被硬编码未报警");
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
var prefixZip = Apply("groupZip", [Path.Combine(folder, "001_证明.pdf"), Path.Combine(folder, "001_申请表.pdf"), f1]);
using (var zip = ZipFile.OpenRead(Path.Combine(prefixZip.Stage, "分组-001-001.zip")))
    Check(zip.Entries.Count == 2 && WithState(prefixZip.Items, "review") == 1, "前缀分组或未分组隔离失败");
var folderZip = Apply("groupZip", inputs, new { groupBy = "folder" });
Check(Directory.GetFiles(folderZip.Stage, "*.zip").Length == 2, "按目录分组失败");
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
