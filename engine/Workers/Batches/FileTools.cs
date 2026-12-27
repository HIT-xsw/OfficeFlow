using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OfficeFlow;

public static class FileTools
{
    private static readonly Regex DeviceName = new(@"^(?:CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³]|CONIN\$|CONOUT\$)(?:\.|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public static object Run(string action, JsonElement args, string stage)
    {
        stage = Batches.CheckedPath(stage, true);
        var paths = args.GetProperty("files").EnumerateArray()
            .Select(p => Batches.CheckedPath(p.GetString() ?? "", false)).ToArray();
        if (paths.Length == 0) throw new InvalidDataException("请选择至少一份文件。");
        if (paths.Any(path => path.StartsWith(Path.TrimEndingDirectorySeparator(stage) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("输入文件不得位于任务暂存目录。");
        var items = new List<object>();
        string summary;
        switch (action)
        {
            case "rename":
            case "classify":
                var prefix = "材料";
                if (action == "rename" && args.TryGetProperty("options", out var options) &&
                    options.ValueKind == JsonValueKind.Object && options.TryGetProperty("prefix", out var p) &&
                    !string.IsNullOrWhiteSpace(p.GetString())) prefix = p.GetString()!.Trim();
                if (prefix.Length > 120) throw new InvalidDataException("文件名前缀过长。");
                SafePart(prefix);
                Copy(paths, stage, prefix, action == "classify", items);
                summary = $"{(action == "rename" ? "已顺序编号" : "已按扩展名分类")} {paths.Length} 份副本，原件未改动。";
                break;
            case "duplicates":
                summary = Duplicates(paths.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), stage, items);
                break;
            case "zip":
                Package(paths, stage, items);
                summary = $"已将 {paths.Length} 份文件打入材料打包.zip，重名文件按顺序编号。";
                break;
            case "groupZip":
                var folders = args.TryGetProperty("options", out var opts) && opts.ValueKind == JsonValueKind.Object &&
                    opts.TryGetProperty("groupBy", out var mode) && mode.GetString() == "folder";
                int pending = 0, count = 0;
                var groups = paths.GroupBy(path => folders ? Path.GetDirectoryName(path)! :
                    Path.GetFileNameWithoutExtension(path).Split('_') is [var key, _, ..] ? key.Trim() : "", StringComparer.OrdinalIgnoreCase);
                foreach (var group in groups)
                {
                    if (string.IsNullOrWhiteSpace(group.Key))
                    {
                        foreach (var path in group)
                            items.Add(new { key = $"unassigned:{++pending}", label = Path.GetFileName(path), state = "review",
                                reason = "缺少下划线前缀，未打包", source = path, file = "" });
                        continue;
                    }
                    var label = folders ? Path.GetFileName(group.Key) : group.Key;
                    if (label.Length == 0) label = "根目录";
                    Package(group.ToArray(), stage, items, SafePart($"分组-{++count:D3}-{label}.zip"));
                }
                summary = $"已按{(folders ? "父文件夹" : "下划线前缀")}打包 {count} 组，另有 {pending} 份待核。";
                break;
            default: throw new InvalidDataException($"未识别的文件操作 {action}。");
        }
        return new { items, summary };
    }

    private static string SafePart(string text)
    {
        if (text.Length is 0 or > 255 || text.EndsWith('.') || text.EndsWith(' ') || text.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            text.IndexOfAny(['/', '\\', ':']) >= 0 || DeviceName.IsMatch(text))
            throw new InvalidDataException("文件名或目录名含有非法字符、保留名称或长度超限。");
        return text;
    }

    private static string Unique(HashSet<string> used, string folder, string name)
    {
        var stem = Path.GetFileNameWithoutExtension(name);
        var ext = Path.GetExtension(name);
        for (int n = 1; ; n++)
        {
            string candidate = n == 1 ? name : $"{stem} ({n}){ext}";
            var key = Path.Combine(folder, SafePart(candidate));
            if (used.Add(key)) return key;
        }
    }

    private static void Copy(string[] inputs, string stage, string prefix, bool classify, List<object> items)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < inputs.Length; i++)
        {
            var path = inputs[i];
            var ext = Path.GetExtension(path);
            var dir = "";
            if (classify)
            {
                dir = ext.Length > 1 ? ext[1..].ToLowerInvariant() : "无扩展名";
                if (DeviceName.IsMatch(dir)) dir = "_" + dir;
                var directory = Path.Combine(stage, SafePart(dir));
                Directory.CreateDirectory(directory);
                Batches.CheckedPath(directory, true);
            }
            var file = Unique(used, dir, classify ? Path.GetFileName(path) : $"{prefix}{i + 1:D3}{ext}");
            using var source = File.OpenRead(Batches.CheckedPath(path, false));
            using var target = new FileStream(Path.Combine(stage, file), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            source.CopyTo(target);
            items.Add(new { key = $"input:{i + 1}", label = Path.GetFileName(path), source = path, state = "done", reason = "", file });
        }
    }

    private static string Duplicates(string[] paths, string stage, List<object> items)
    {
        var input = paths.Select(path =>
        {
            using var source = File.OpenRead(Batches.CheckedPath(path, false));
            return (Path: path, Size: source.Length, Digest: Convert.ToHexString(SHA256.HashData(source)));
        }).ToList();
        var groups = input.GroupBy(r => (r.Size, r.Digest)).Where(g => g.Count() > 1)
            .Select((g, i) => (g.Key, Index: i + 1)).ToDictionary(g => g.Key, g => g.Index);
        const string report = "文件查重清单.xlsx";
        int shared = 0;
        var rows = new List<object?[]>();
        foreach (var r in input)
        {
            var group = groups.GetValueOrDefault((r.Size, r.Digest));
            var note = group == 0 ? "唯一" : $"重复组 {group}";
            if (group != 0) shared++;
            rows.Add([note, Path.GetFileName(r.Path), r.Size.ToString(System.Globalization.CultureInfo.InvariantCulture), r.Digest, r.Path]);
            items.Add(new { key = $"input:{rows.Count}", label = Path.GetFileName(r.Path), source = r.Path, state = "done", reason = note, file = "" });
        }
        BatchWorkbook.Write(stage, report, ["结果", "文件名", "字节数", "SHA-256", "来源路径"], rows);
        items.Add(new { key = "duplicates:report", label = "文件查重清单", kind = "report", state = "done", reason = "", file = report });
        return $"检查 {paths.Length} 个不同路径，{groups.Count} 组共 {shared} 个文件内容相同。未删除任何原件。";
    }

    private static void Package(string[] paths, string stage, List<object> items, string file = "材料打包.zip")
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var output = new FileStream(Path.Combine(stage, file), FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, false, Encoding.UTF8);
        for (var i = 0; i < paths.Length; i++)
        {
            var path = paths[i];
            var entry = Unique(names, "", Path.GetFileName(path));
            using var input = File.OpenRead(Batches.CheckedPath(path, false));
            using var stream = BatchWorkbook.NewEntry(zip, entry);
            input.CopyTo(stream);
            items.Add(new { key = $"{file}:{i + 1}", label = Path.GetFileName(path), source = path, state = "done", reason = file + " 内：" + entry, file = "" });
        }
        items.Add(new { key = "zip:" + file, label = Path.GetFileNameWithoutExtension(file), state = "done", reason = "", file });
    }
}
