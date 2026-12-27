using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("纸舟 OfficeFlow 离线安装")]
[assembly: AssemblyProduct("OfficeFlow")]

internal sealed class Setup : Form
{
    private const string Product = "纸舟 OfficeFlow";
    private const string Prefix = @"OfficeFlow-win-x64\";
    private const string AppPath = @"resources\app\";
    private const string EnginePath = AppPath + @"bin\engine\";
    private const string EntryPage = AppPath + @"dist\index.html";
    private static readonly string[] Required = {
        "OfficeFlow.exe", "icudtl.dat", "resources.pak", "v8_context_snapshot.bin",
        @"locales\zh-CN.pak", AppPath + "package.json", AppPath + @"desktop\main.cjs",
        AppPath + @"desktop\preload.cjs", AppPath + @"desktop\runner.cjs", AppPath + @"desktop\tools.json",
        AppPath + @"desktop\components.cjs", EnginePath + @"Workers\Documents\RenderPages.ps1",
        EnginePath + @"Workers\Vision\OfflineVision.ps1", EnginePath + @"Workers\Vision\reader.cjs", EntryPage,
        EnginePath + "OfficeFlow.Engine.exe", EnginePath + "OfficeFlow.Engine.dll",
        EnginePath + "OfficeFlow.Engine.deps.json", EnginePath + "OfficeFlow.Engine.runtimeconfig.json",
        EnginePath + "hostfxr.dll", EnginePath + "hostpolicy.dll", EnginePath + "coreclr.dll",
        EnginePath + "clrjit.dll", EnginePath + "System.Private.CoreLib.dll",
        EnginePath + "Microsoft.Data.Sqlite.dll", EnginePath + "SQLitePCLRaw.core.dll",
        EnginePath + "SQLitePCLRaw.provider.winsqlite3.dll",
        EnginePath + "PdfSharp.dll", EnginePath + "UglyToad.PdfPig.dll",
        EnginePath + @"Workers\Vision\WinVision.ps1", EnginePath + @"Workers\Image\Image.ps1"
    };
    private readonly TextBox folder = new TextBox();
    private readonly CheckBox menu = new CheckBox();
    private readonly CheckBox desktop = new CheckBox();
    private readonly Button browse = new Button();
    private readonly Button install = new Button();
    private readonly Button cancel = new Button();
    private readonly Label status = new Label();
    private bool busy;

    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new Setup());
    }

    private T Place<T>(T control, int x, int y, int w, int h, string text) where T : Control
    {
        control.SetBounds(x, y, w, h);
        control.Text = text;
        Controls.Add(control);
        return control;
    }

    private Setup()
    {
        SuspendLayout();
        Font = new Font("Microsoft YaHei UI", 9F);
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = Product + " · 当前用户安装";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        ClientSize = new Size(584, 344);
        BackColor = Color.White;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Color accent = Color.FromArgb(20, 124, 96);
        Label title = Place(new Label(), 24, 19, 520, 40, "安装 " + Product);
        title.Font = new Font(Font.FontFamily, 16F, FontStyle.Bold);
        title.ForeColor = accent;
        Place(new Label(), 26, 67, 530, 25, "仅为当前用户安装。请选择可写的新目录或空目录。");
        Place(folder, 27, 100, 434, 30, Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "OfficeFlow"));
        Place(browse, 472, 97, 84, 30, "浏览…");
        browse.Click += delegate {
            using (var dialog = new FolderBrowserDialog()) {
                dialog.Description = "选择上级文件夹。安装程序会在其中创建 OfficeFlow 目录。";
                if (dialog.ShowDialog(this) == DialogResult.OK)
                    folder.Text = Path.Combine(dialog.SelectedPath, "OfficeFlow");
            }
        };
        Place(menu, 28, 145, 500, 26, "创建开始菜单快捷方式").Checked = true;
        Place(desktop, 28, 177, 500, 26, "创建桌面快捷方式");
        Place(status, 26, 221, 530, 55, "全程离线。安装后可双击 OfficeFlow.exe 运行。\r\n卸载时请先备份个人文件，再手动移除程序和快捷方式。");
        status.ForeColor = Color.FromArgb(75, 90, 85);
        Place(cancel, 347, 285, 90, 36, "取消");
        cancel.Click += delegate { Close(); };
        Place(install, 449, 285, 105, 36, "安装");
        install.FlatStyle = FlatStyle.Flat;
        install.BackColor = accent;
        install.ForeColor = Color.White;
        install.Click += InstallClick;
        AcceptButton = install;
        CancelButton = cancel;
        FormClosing += delegate(object sender, FormClosingEventArgs e) { if (busy) e.Cancel = true; };
        ResumeLayout(true);
    }

    private void SetBusy(bool value)
    {
        busy = value;
        folder.Enabled = menu.Enabled = desktop.Enabled = browse.Enabled =
            install.Enabled = cancel.Enabled = !busy;
        UseWaitCursor = busy;
    }

    private async void InstallClick(object sender, EventArgs args)
    {
        string target = folder.Text.Trim();
        bool started = false;
        SetBusy(true);
        try {
            if (target.Length < 4 || target[1] != ':' || (target[2] != '\\' && target[2] != '/'))
                throw new IOException("请使用本地盘符开头的完整目录。");
            target = Path.GetFullPath(target).TrimEnd('\\');
            if (target.Length < 4) throw new IOException("请在磁盘根目录下选择一个单独的安装目录。");
            status.Text = "正在检查路径、可用空间和安装内容，然后解压程序及文档引擎…";
            await Task.Run(delegate {
                using (Stream data = Assembly.GetExecutingAssembly().GetManifestResourceStream("OfficeFlow.zip")) {
                    if (data == null) throw new IOException("安装程序不含完整安装文件。");
                    using (var zip = new ZipArchive(data, ZipArchiveMode.Read, false))
                        Extract(target, zip, delegate { started = true; });
                }
            });
        } catch (Exception error) {
            SetBusy(false);
            status.Text = started ? "未完成安装。请保留并核对已写入的文件，重试时选择新目录。"
                                  : "未通过安装前检查，尚未解压。";
            string reason = error is PathTooLongException ? "安装路径过长，请改用较短的本地目录。" : error.Message;
            string details = started ? "\r\n\r\n可能保留了部分文件，请勿启动其中的程序。请核对后改选空目录重试。\r\n" + target
                                     : "\r\n\r\n尚未向安装目录写入文件。";
            MessageBox.Show(this, reason + details, Product, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        string warnings = "";
        if (menu.Checked) warnings += MakeLink(target, Environment.SpecialFolder.Programs, "开始菜单");
        if (desktop.Checked) warnings += MakeLink(target, Environment.SpecialFolder.DesktopDirectory, "桌面");
        busy = false;
        UseWaitCursor = false;
        MessageBox.Show(this, "程序已安装到\r\n" + target + "\r\n\r\n双击 OfficeFlow.exe 即可使用。" + warnings,
            Product, MessageBoxButtons.OK, warnings.Length == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        Close();
    }

    private static void CheckSpace(long needed, long available)
    {
        if (needed > available)
            throw new IOException(String.Format("安装文件需至少 {0} MiB，当前可用 {1} MiB。请释放空间或更换磁盘。",
                Math.Ceiling(needed / 1048576d), Math.Floor(available / 1048576d)));
    }

    private static void CheckDestination(string target)
    {
        if (target.Length >= 248) throw new PathTooLongException();
        for (var d = new DirectoryInfo(target); d != null; d = d.Parent) {
            if (d.Exists && (d.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("请选择普通文件夹，安装路径不能经过目录联接或符号链接。");
        }
        if (File.Exists(target) || (Directory.Exists(target) && Directory.GetFileSystemEntries(target).Length > 0))
            throw new IOException("请选择新的安装目录或空目录，避免覆盖已有文件。");
    }

    private static void CheckContents(Dictionary<string, ZipArchiveEntry> files)
    {
        foreach (string name in Required) {
            if (!files.ContainsKey(name) || files[name].Length == 0)
                throw new IOException("安装包缺少必要文件，请重新获取完整安装包。\r\n" + name);
        }
        // Verify the actual hashed bundle names referenced by Vite, not a stale
        // JavaScript or CSS file that happens to exist in the assets directory.
        string html;
        using (var reader = new StreamReader(files[EntryPage].Open())) html = reader.ReadToEnd();
        bool hasScript = false;
        foreach (Match match in Regex.Matches(html, @"(?:src|href)\s*=\s*[""'](?:\./)?(assets/[^""']+\.(js|css))[""']", RegexOptions.IgnoreCase)) {
            string name = AppPath + @"dist\" + match.Groups[1].Value.Replace('/', '\\');
            if (!files.ContainsKey(name) || files[name].Length == 0)
                throw new IOException("安装包缺少界面文件，请重新获取完整安装包。\r\n" + name);
            if (name.EndsWith(".js", StringComparison.OrdinalIgnoreCase)) hasScript = true;
        }
        if (!hasScript) throw new IOException("无法确认应用界面的启动脚本。请重新获取完整安装包。");
    }

    private static void WriteEntry(ZipArchiveEntry entry, string destination)
    {
        using (var source = entry.Open())
        using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
            source.CopyTo(output);
            if (output.Length != entry.Length) throw new IOException("安装文件不完整 " + entry.FullName);
        }
    }

    private static void Extract(string target, ZipArchive zip, Action starting)
    {
        CheckDestination(target);
        string root = target + "\\";
        var files = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        long bytes = 0;
        foreach (var entry in zip.Entries) {
            string item = entry.FullName.Replace('/', '\\');
            if (!item.StartsWith(Prefix, StringComparison.Ordinal))
                throw new IOException("安装内容的根目录无效。");
            string relative = item.Substring(Prefix.Length);
            if (relative == "" || relative.EndsWith("\\", StringComparison.Ordinal) ||
                relative.Equals("portable.flag", StringComparison.OrdinalIgnoreCase)) continue;
            if (Path.IsPathRooted(relative) || relative.Contains(":") ||
                relative.StartsWith(@"UserData\", StringComparison.OrdinalIgnoreCase))
                throw new IOException("安装内容含无效路径或用户数据。请重新获取完整安装包。");
            foreach (var part in relative.Split('\\')) {
                if (part.Length == 0 || part.EndsWith(".") || part.EndsWith(" ") ||
                    part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                    throw new IOException("安装文件路径无效。");
            }
            string file = Path.GetFullPath(Path.Combine(target, relative));
            if (file.Length >= 260 || Path.GetDirectoryName(file).Length >= 248)
                throw new PathTooLongException();
            if (!file.StartsWith(root, StringComparison.OrdinalIgnoreCase) || files.ContainsKey(relative))
                throw new IOException("安装内容含越界或重复路径。");
            files.Add(relative, entry);
            bytes = checked(bytes + entry.Length);
        }
        CheckContents(files);
        CheckSpace(bytes, new DriveInfo(Path.GetPathRoot(target)).AvailableFreeSpace);
        CheckDestination(target);
        starting();
        Directory.CreateDirectory(target);
        foreach (var pair in files) {
            if (pair.Key.Equals("OfficeFlow.exe", StringComparison.OrdinalIgnoreCase)) continue;
            string file = Path.Combine(target, pair.Key);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            WriteEntry(pair.Value, file);
        }
        // An interrupted install must not leave a launchable, incomplete app.
        string tempExe = Path.Combine(target, "OfficeFlow.exe.installing");
        WriteEntry(files["OfficeFlow.exe"], tempExe);
        File.Move(tempExe, Path.Combine(target, "OfficeFlow.exe"));
    }

    private static string MakeLink(string target, Environment.SpecialFolder type, string location)
    {
        try {
            string path = Environment.GetFolderPath(type);
            if (String.IsNullOrEmpty(path)) throw new IOException("未找到当前用户目录。");
            string file = Path.Combine(path, Product + ".lnk");
            if (File.Exists(file)) return "\r\n已保留" + location + "的同名快捷方式，请手动更新。";
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
            dynamic link = shell.CreateShortcut(file);
            link.TargetPath = Path.Combine(target, "OfficeFlow.exe");
            link.WorkingDirectory = target;
            link.Description = Product;
            string icon = Path.Combine(target, @"resources\app\dist\logo.ico");
            if (File.Exists(icon)) link.IconLocation = icon + ",0";
            link.Save();
            return "";
        } catch (Exception error) {
            return "\r\n" + location + "快捷方式未创建。" + error.Message;
        }
    }
}
