using System.Text;

namespace OfficeFlow;

public static partial class Notifications
{
    internal static string LibreOfficePath()
    {
        var selected = Environment.GetEnvironmentVariable("OFFICEFLOW_SOFFICE")?.Trim().Trim('"');
        if (!string.IsNullOrEmpty(selected))
        {
            if (Path.IsPathFullyQualified(selected) && File.Exists(selected)) return selected;
            throw new InvalidDataException("已配置的 LibreOffice 组件不存在，请检查组件路径。");
        }
        var names = OperatingSystem.IsWindows() ? new[] { "soffice.com", "soffice.exe" } : ["soffice"];
        var folders = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "components", "libreoffice", "program"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "LibreOffice", "program"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "LibreOffice", "program")
        };
        foreach (var folder in folders.Where(Path.IsPathFullyQualified))
            foreach (var name in names)
                if (File.Exists(Path.Combine(folder, name))) return Path.Combine(folder, name);
        if (!OperatingSystem.IsWindows())
        {
            var system = OperatingSystem.IsMacOS() ? "/Applications/LibreOffice.app/Contents/MacOS/soffice" : "/usr/bin/soffice";
            if (File.Exists(system)) return system;
        }
        throw new InvalidDataException("缺少 LibreOffice 文档转换组件，请先添加组件。");
    }

    internal static void Upgrade(string source, string destination)
    {
        string ext = Path.GetExtension(source).ToLowerInvariant();
        string format = ext switch
        {
            ".doc" => "docx:Office Open XML Text",
            ".xls" => "xlsx:Calc Office Open XML",
            ".ppt" => "pptx:Impress Office Open XML",
            _ => throw new InvalidDataException("升级仅支持 DOC、XLS、PPT 文件。")
        };
        var work = WorkDirectory(destination, shortPath: true);
        try
        {
            string copy = Path.Combine(work.FullName, "legacy" + ext);
            using (var stream = File.OpenRead(source))
            {
                if (stream.Length is < 512 or > 67_108_864)
                    throw new InvalidDataException("旧版文档不完整或超过 64 MB。");
                var bytes = new byte[stream.Length];
                stream.ReadExactly(bytes);
                if (!bytes.AsSpan().StartsWith(new byte[] { 0xd0,0xcf,0x11,0xe0,0xa1,0xb1,0x1a,0xe1 }))
                    throw new InvalidDataException("仅支持常规 Office 二进制文档，请勿直接修改扩展名。");
                // OLE directory names are UTF-16LE. The isolated converter also disables macro execution.
                foreach (string token in new[] { "VBA", "Macros", "_VBA_PROJECT", "EncryptedPackage", "EncryptionInfo", "ObjectPool" })
                    if (bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes(token + "\0")) >= 0)
                        throw new InvalidDataException("检测到宏、嵌入对象或加密标记，请先另存无动态内容的副本。");
                File.WriteAllBytes(copy, bytes);
            }
            ExportLibreOffice(work.FullName, copy, format);
            var converted = copy + "x";
            if (!File.Exists(converted)) throw new InvalidDataException("转换失败，请确认文件未加密、未损坏且扩展名正确。");
            ValidateOfficeCopy(converted);
            File.Move(converted, destination, false);
        }
        finally
        {
            try { work.Delete(true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
