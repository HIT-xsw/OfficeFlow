using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using System.Threading;
using PdfSharp.Pdf.IO;

namespace OfficeFlow;

public static partial class Notifications
{
    // Only explicit user selection runs desktop Office. Never attach to an existing user session.
    private static string ExportNative(Dictionary<string, string> row, string template, bool isFile, string text, string output, string engine)
    {
        if (engine is not ("word" or "libreoffice")) throw new InvalidDataException("请选择可用的 PDF 导出引擎。");
        if (engine == "word" && !OperatingSystem.IsWindows())
            throw new InvalidDataException("仅 Windows 桌面支持 Microsoft Word 导出。");
        if (File.Exists(output)) throw new InvalidDataException("输出位置已有同名文件。");
        var stage = WorkDirectory(output, engine != "word");
        try
        {
            string original = Path.Combine(stage.FullName, "notice.docx");
            if (isFile) FillDocx(row, template, original);
            else WriteTemplate(original, text.ReplaceLineEndings("\n").Split('\n'));
            var (pages, _) = ConvertCopy(stage.FullName, original, output, engine);
            return pages > 1 ? $"通知已换页，共 {pages} 页，请确认版面。" : "";
        }
        finally
        {
            try { stage.Delete(true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // An external process may still be releasing its own temporary profile.
            }
        }
    }

    private static DirectoryInfo WorkDirectory(string output, bool shortPath = false)
    {
        var parent = Path.GetDirectoryName(Path.GetFullPath(output))!;
        if (!Directory.Exists(parent)) throw new InvalidDataException("输出目录不存在。");
        // LibreOffice creates deeply nested profile files. Keep the entire conversion away
        // from long output paths, then transfer only the validated result to the journal stage.
        if (shortPath) return Directory.CreateTempSubdirectory("of-");
        return Directory.CreateDirectory(Path.Combine(parent, ".render-" + Guid.NewGuid().ToString("N")));
    }

    internal static (int Pages, string Note) OfficeToPdf(string source, string output, string engine)
    {
        var ext = Path.GetExtension(source).ToLowerInvariant();
        if (ext is not (".docx" or ".xlsx" or ".pptx"))
            throw new InvalidDataException("仅支持无宏的 DOCX、XLSX、PPTX。");
        if (File.Exists(output)) throw new InvalidDataException("已有同名输出。");
        var work = WorkDirectory(output, engine != "word");
        try
        {
            string copy = Path.Combine(work.FullName, "document" + ext);
            File.Copy(source, copy, overwrite: false);
            return ConvertCopy(work.FullName, copy, output, engine);
        }
        finally
        {
            try { work.Delete(true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static (int Pages, string Note) ConvertCopy(string dir, string input, string output, string engine)
    {
        ValidateOfficeCopy(input);
        string converted = Path.ChangeExtension(input, ".pdf");
        string note = "";
        if (engine == "word")
        {
            if (!OperatingSystem.IsWindows()) throw new InvalidDataException("Microsoft Office 导出仅适用于 Windows 桌面版。");
            note = ExportOffice(input, converted);
        }
        else if (engine is "libreoffice" or "builtin") ExportLibreOffice(dir, input);
        else throw new InvalidDataException("未知的 Office 转换引擎。");
        if (!File.Exists(converted)) throw new InvalidDataException("没有收到转换后的 PDF，请检查转换组件。");
        int pages;
        using (var pdf = PdfReader.Open(converted, PdfDocumentOpenMode.Import)) pages = pdf.PageCount;
        if (pages < 1) throw new InvalidDataException("转换结果为空，请检查源文件。");
        File.Move(converted, output, overwrite: false);
        return (pages, (engine == "word" ? "Microsoft Office 原生导出。" : "LibreOffice 离线导出。") + note);
    }

    internal static void ValidateOfficeCopy(string path)
    {
        using var source = ZipFile.OpenRead(path);
        string required = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".docx" => BodyPart, ".xlsx" => "xl/workbook.xml", ".pptx" => "ppt/presentation.xml",
            _ => throw new InvalidDataException("不支持的文档类型。")
        };
        if (source.GetEntry(required) == null || source.Entries.Count > 4096 ||
            source.Entries.Sum(p => p.Length) > 256L * 1024 * 1024 ||
            source.Entries.Select(p => p.FullName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != source.Entries.Count)
            throw new InvalidDataException("Office 文件内容异常或过大，无法转换。");
        var types = ReadXml(source.GetEntry("[Content_Types].xml"));
        static bool UnsafeType(string s) => Regex.IsMatch(s, "vbaProject|macroEnabled|macrosheet|activeX|oleObject|externalLink|connections|queryTable",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (types.Root!.Elements().Any(x => UnsafeType((string?)x.Attribute("ContentType") ?? "")))
            throw new InvalidDataException("为防止启动宏或外部数据连接，请使用无动态内容的副本。");
        foreach (var part in source.Entries)
        {
            if (UnsafeType(part.FullName)) throw new InvalidDataException("文件包含不支持的活动内容。");
            if (part.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase) &&
                ReadXml(part).Root!.Elements().Any(r => UnsafeType((string?)r.Attribute("Type") ?? "") ||
                (string.Equals((string?)r.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase) &&
                 !((string?)r.Attribute("Type") ?? "").EndsWith("/hyperlink", StringComparison.Ordinal))))
                throw new InvalidDataException("文件引用外部内容，请先将资源嵌入文档。");
            if (IsPrinted(part.FullName)) _ = ReadPart(part);
        }
    }

    private static void ExportLibreOffice(string dir, string source, string format = "pdf")
    {
        string path = LibreOfficePath();
        string root = Path.Combine(dir, "profile");
        string user = Directory.CreateDirectory(Path.Combine(root, "user")).FullName;
        // Per-conversion security settings never touch an installed user's profile.
        File.WriteAllText(Path.Combine(user, "registrymodifications.xcu"), """
            <?xml version="1.0" encoding="UTF-8"?>
            <oor:items xmlns:oor="http://openoffice.org/2001/registry">
              <item oor:path="/org.openoffice.Office.Common/Security/Scripting">
                <prop oor:name="MacroSecurityLevel" oor:op="fuse"><value>3</value></prop>
                <prop oor:name="DisableMacrosExecution" oor:op="fuse"><value>true</value></prop>
              </item>
            </oor:items>
            """);
        var profile = new Uri(root).AbsoluteUri;
        var info = new ProcessStartInfo(path)
        {
            CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = dir,
            RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList =
            {
                "-env:UserInstallation=" + profile, "--headless", "--norestore", "--nodefault",
                "--convert-to", format, "--outdir", dir, source
            }
        };
        using var process = Process.Start(info) ?? throw new InvalidDataException("无法启动 LibreOffice 组件。");
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        var watch = Stopwatch.StartNew();
        var control = Environment.GetEnvironmentVariable("OFFICEFLOW_CONTROL");
        int nextReport = 0;
        try
        {
            while (!process.WaitForExit(500))
            {
                if (watch.Elapsed.TotalSeconds >= 180)
                    throw new InvalidDataException("LibreOffice 导出超时，请检查文件后重试。");
                if (watch.Elapsed.TotalSeconds >= nextReport || File.Exists(control))
                {
                    watch.Stop();
                    Progress.Report("等待 LibreOffice 导出", 1, 1);
                    watch.Start();
                    nextReport = (int)watch.Elapsed.TotalSeconds + 5;
                }
            }
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5_000);
            }
        }
        if (process.ExitCode != 0) throw new InvalidDataException($"LibreOffice 导出失败，退出码 {process.ExitCode}。");
    }

    private static readonly object OfficeGate = new();

    [SupportedOSPlatform("windows")]
    private static string ExportOffice(string source, string output)
    {
        var (product, exe) = Path.GetExtension(source) switch
        {
            ".docx" => ("Word", "WINWORD"), ".xlsx" => ("Excel", "EXCEL"), ".pptx" => ("PowerPoint", "POWERPNT"),
            _ => throw new InvalidDataException("不支持此 Office 文件类型。")
        };
        Type appType = Type.GetTypeFromProgID(product + ".Application")
            ?? throw new InvalidDataException($"未安装 Microsoft {product}，请使用其他导出引擎。");
        Exception? failure = null;
        string note = "";
        var thread = new Thread(() =>
        {
            dynamic? app = null, docs = null, file = null;
            object? alerts = null, security = null, eventsEnabled = null;
            Process? instance = null;
            bool ours = false;
            bool WordIsIdle()
            {
                dynamic? windows = null, protectedViews = null, documents = null;
                try
                {
                    if (!ours || app is null) return false;
                    if (Convert.ToBoolean(app.Visible) || Convert.ToBoolean(app.UserControl)) return false;
                    windows = app.Windows;
                    protectedViews = app.ProtectedViewWindows;
                    documents = app.Documents;
                    return windows.Count == 0 && protectedViews.Count == 0 && documents.Count == 0;
                }
                finally
                {
                    Release((object?)windows);
                    Release((object?)protectedViews);
                    Release((object?)documents);
                }
            }
            void Release(object? proxy)
            {
                if (proxy is null || !Marshal.IsComObject(proxy)) return;
                try { Marshal.FinalReleaseComObject(proxy); }
                catch (Exception ex) { failure ??= ex; }
            }
            try
            {
                app = Activator.CreateInstance(appType) ?? throw new InvalidDataException($"启动 {product} 失败。");
                docs = product == "Word" ? app.Documents : product == "Excel" ? app.Workbooks : app.Presentations;
                if (docs.Count != 0 || Convert.ToBoolean(app.Visible))
                    throw new InvalidDataException($"{product} 已有活动窗口，本次未修改或关闭相关文档。");
                var started = Process.GetProcessesByName(exe);
                if (started.Length == 1) instance = started[0];
                else foreach (var process in started) process.Dispose();
                ours = true;
                alerts = app.DisplayAlerts;
                security = app.AutomationSecurity;
                if (product == "Excel") eventsEnabled = app.EnableEvents;
                app.AutomationSecurity = 3; // msoAutomationSecurityForceDisable
                if (product == "Word")
                {
                    app.DisplayAlerts = 0;
                    file = docs.Open(source, ConfirmConversions: false, ReadOnly: true, AddToRecentFiles: false, Visible: false);
                    file.ExportAsFixedFormat(output, 17, OpenAfterExport: false, Item: 0, IncludeDocProps: false);
                }
                else if (product == "Excel")
                {
                    app.DisplayAlerts = false;
                    app.EnableEvents = false;
                    file = docs.Open(source, UpdateLinks: 0, ReadOnly: true, IgnoreReadOnlyRecommended: true, AddToMru: false);
                    file.ExportAsFixedFormat(0, output, IncludeDocProperties: false, OpenAfterPublish: false);
                }
                else
                {
                    app.DisplayAlerts = 1;
                    file = docs.Open(source, ReadOnly: -1, Untitled: 0, WithWindow: 0);
                    file.SaveAs(output, 32); // ppSaveAsPDF
                }
            }
            catch (Exception ex) { failure = ex; }
            finally
            {
                try
                {
                    if (product == "PowerPoint") file?.Close();
                    else if (product == "Excel") file?.Close(false);
                    else file?.Close(0);
                }
                catch (Exception ex) { failure ??= ex; }
                Release((object?)file);
                file = null;
                bool canQuit = false;
                try
                {
                    // Closing a hidden Word document can release its document collection asynchronously.
                    if (ours && product == "Word" && docs is not null)
                        for (int attempt = 0; attempt < 10 && docs.Count != 0 && !Convert.ToBoolean(app?.Visible); attempt++)
                            Thread.Sleep(100);
                    canQuit = ours && docs is not null && docs.Count == 0 && !Convert.ToBoolean(app?.Visible);
                    if (ours && !canQuit && app is not null)
                    {
                        note = $"{product} 仍有其他文档或活动窗口，本次未关闭应用。";
                        // A user may have opened another document during conversion.
                        if (eventsEnabled != null) app.EnableEvents = eventsEnabled;
                        if (alerts != null) app.DisplayAlerts = alerts;
                        if (security != null) app.AutomationSecurity = security;
                    }
                }
                catch (Exception ex) { failure ??= ex; }
                Release((object?)docs);
                docs = null;
                try
                {
                    if (canQuit && app is not null)
                    {
                        if (product == "Word")
                        {
                            canQuit = WordIsIdle();
                            if (canQuit) app.Quit(0);
                            else note = "Word 仍在使用，已保留现有会话。";
                        }
                        else app.Quit();
                    }
                }
                catch (Exception ex) { failure ??= ex; }
                Release((object?)app);
                app = null;
                // A normal Office shutdown can take several seconds. Never kill a process.
                try
                {
                    if (instance != null && canQuit && !instance.WaitForExit(12_000))
                        note = $"{product} 尚在后台运行，后续文件可能需要稍后重试。";
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    note = $"未能确认 {product} 已退出。";
                }
                finally { instance?.Dispose(); }
            }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        lock (OfficeGate)
        {
            var openApps = Process.GetProcessesByName(exe);
            foreach (var p in openApps) p.Dispose();
            if (openApps.Length > 0)
                throw new InvalidDataException($"{product} 正在运行，为保护打开的文档，请先关闭或选择其他引擎。");
            thread.Start();
            if (!thread.Join(90_000)) throw new InvalidDataException($"{product} 导出超时，请检查是否有弹窗或文件锁定。");
        }
        if (failure != null) throw new InvalidDataException($"{product} 导出失败，请检查是否可用。" + failure.Message, failure);
        return note;
    }
}
