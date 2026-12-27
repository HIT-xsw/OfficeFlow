using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace OfficeFlow;

public static partial class Batches
{
    private static readonly string[] Categories = ["照片", "申请表", "证明"];
    private sealed record Attachment(string Path, string Id, string Person, string Kind, string Error);

    // Match an entire ID before the first separator. Never use a person's name or an ID prefix as a fallback.
    private static Attachment Identify(string path)
    {
        var stem = Path.GetFileNameWithoutExtension(path);
        var parts = stem.Split('_', StringSplitOptions.TrimEntries);
        var key = parts.Length < 2 ? "" : parts[0];
        var kind = parts[^1];
        var person = parts.Length == 3 ? parts[1] : "";
        var ext = Path.GetExtension(path).ToLowerInvariant();
        var image = ext is ".jpg" or ".jpeg" or ".png" or ".bmp" or ".webp" or ".heic" or ".tif" or ".tiff";
        string error;
        if (parts.Length is not (2 or 3) || !Categories.Contains(kind) || parts.Any(string.IsNullOrWhiteSpace))
            error = "文件名应为 编号_类型 或 编号_姓名_类型";
        else if (!image && (kind == "照片" || ext is not (".doc" or ".docx" or ".pdf" or ".ofd" or ".xls" or ".xlsx")))
            error = "不支持的附件格式";
        else if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            error = "附件为链接";
        else if (new FileInfo(path).Length == 0)
            error = "附件为空";
        else error = "";
        return new Attachment(path, key, person, kind, error);
    }

    private static string Archive(Sheet sheet, string roster, string folder, JsonElement options, string stage, List<object> items)
    {
        var id = sheet.Column(options, "idColumn", IdNames);
        var name = sheet.Column(options, "nameColumn", ["姓名", "名字", "申请人", "申请人姓名", "学生姓名", "Name"]);
        if (id == name) throw new InvalidDataException("编号列与姓名列不能相同。");
        var required = Categories;
        if (options.ValueKind == JsonValueKind.Object && options.TryGetProperty("required", out var list))
        {
            if (list.ValueKind != JsonValueKind.Array) throw new InvalidDataException("必交材料应为一个列表。");
            required = list.EnumerateArray().Select(v => v.ToString().Trim()).Distinct().ToArray();
            if (required.Length == 0 || required.Except(Categories).Any())
                throw new InvalidDataException("请在照片、申请表、证明中选择至少一种必交材料。");
        }

        // A duplicate in an excluded row is still ambiguous for the attachments that share its ID.
        var counts = sheet.Data.Skip(1).Where(r => r.Any(c => !string.IsNullOrWhiteSpace(c)))
            .GroupBy(row => Value(row, id), Names).ToDictionary(g => g.Key, g => g.Count(), Names);
        if (counts.Count == 0) throw new InvalidDataException("名单中没有报名人员。");
        var files = Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly)
            .Where(p => !Names.Equals(p, Path.GetFullPath(roster)) && !IsGenerated(Path.GetFileName(p)))
            .OrderBy(p => p, StringComparer.Ordinal)
            .Select(Identify).ToLookup(a => a.Id, Names);

        var report = new List<object?[]>();
        int done = 0, pending = 0, unassigned = 0;
        foreach (var (row, line) in Selected(sheet, options, items))
        {
            var key = Value(row, id);
            var person = Value(row, name);
            var issues = new List<string>();
            if (key.Length == 0) issues.Add("缺少编号");
            else if (counts[key] > 1) issues.Add("名单编号重复");
            if (person.Length == 0) issues.Add("缺少姓名");
            if (key.Contains('_') || key.Length > 80 || key.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                person.Length > 80 || person.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || Formula(key) || Formula(person))
                issues.Add("编号或姓名不适合作为归档文件名");

            var matched = key.Length == 0 ? Array.Empty<Attachment>() : files[key].ToArray();
            foreach (var part in matched)
            {
                if (part.Error.Length > 0) issues.Add($"{Path.GetFileName(part.Path)} {part.Error}");
                if (part.Person.Length > 0 && !Names.Equals(part.Person, person))
                    issues.Add($"{Path.GetFileName(part.Path)} 姓名与名单不符");
            }
            var kinds = matched.ToLookup(a => a.Kind);
            foreach (var kind in Categories)
            {
                var n = kinds[kind].Count();
                if (n == 0 && required.Contains(kind)) issues.Add("缺少" + kind);
                if (n > 1) issues.Add($"{kind}有 {n} 份");
            }

            string output = "";
            var itemKey = key.Length == 0 || counts[key] > 1 ? $"row:{line}" : key;
            if (issues.Count == 0)
            {
                output = $"归档-{key}_{person}.zip";
                try
                {
                    Pack(stage, output, matched);
                    items.Add(new { key = itemKey, label = person, state = "done", reason = "", file = output });
                    done++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    // The executor commits every staged file. An incomplete archive must never reach it.
                    if (File.Exists(Path.Combine(stage, output))) throw;
                    issues.Add("附件无法读取或归档失败，请检查权限、文件占用和可用空间");
                    output = "";
                }
            }

            var reason = string.Join("；", issues);
            if (issues.Count > 0)
            {
                pending++;
                Review(items, itemKey, person, $"名单第 {line} 行 · {reason}");
            }
            report.Add([key, person, issues.Count == 0 ? "已归档" : "待核", reason, line, output,
                string.Join("；", matched.Select(f => Path.GetFileName(f.Path)))]);
        }

        foreach (var file in files.Where(group => group.Key.Length == 0 || !counts.ContainsKey(group.Key)).SelectMany(g => g))
        {
            var filename = Path.GetFileName(file.Path);
            var reason = file.Error.Length == 0 ? "名单无匹配编号" : file.Error;
            Review(items, $"unassigned:{filename}", filename, reason);
            report.Add([file.Id, file.Person, "未匹配", reason, null, "", filename]);
            unassigned++;
        }

        const string manifest = "报名核对清单.xlsx";
        BatchWorkbook.Write(stage, manifest, ["编号", "姓名", "状态", "原因", "名单行", "归档文件", "附件来源"], report);
        Report(items, manifest);
        return $"已归档 {done} 人，待核 {pending} 人，另有 {unassigned} 份未匹配附件。";
    }

    private static bool IsGenerated(string name) =>
        name.StartsWith("~$", StringComparison.Ordinal) ||
        (name.StartsWith("归档-", StringComparison.Ordinal) && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) ||
        (name.StartsWith("报名核对清单", StringComparison.Ordinal) && name.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase));

    private static void Pack(string stage, string file, Attachment[] parts)
    {
        var target = Path.Combine(stage, file);
        var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (output)
            using (var zip = new ZipArchive(output, ZipArchiveMode.Create, false, Encoding.UTF8))
            {
                foreach (var part in parts)
                {
                    using var original = File.OpenRead(CheckedPath(part.Path, false));
                    if (original.Length == 0) throw new InvalidDataException("文件为空。");
                    using var entry = BatchWorkbook.NewEntry(zip, Path.GetFileName(part.Path));
                    original.CopyTo(entry);
                }
            }
        }
        catch
        {
            // FileMode.CreateNew succeeded above. Only remove the partial file created by this invocation.
            File.Delete(target);
            throw;
        }
    }
}
