# 0.1.0 本地验证记录

测试使用虚构样本，目标环境为开发机上的 Windows 11 x64。本页记录单次开发验收的结果，没有据此估算其他文件的识别准确率或行业适用性。

## 通过的检查

| 范围 | 观察结果 |
| --- | --- |
| 120 人通知 | 118 份正常，1 份分页待核对，1 人缺字段。先修复缺字段得到 119 份，再修正超长字段得到 120 份。分页预览不计入正式结果 |
| 40 人报名 | 归档 38 → 39 → 40 人。复查先前结果的摘要和修改时间。每轮重复执行均新增 0 份 |
| 8 份月报 | 待核对行从 3 → 1 → 0，已核净额依次为 3,471.75、3,572.00 和 3,566.00 元。前两轮保留草稿，末轮给出正式表。三次重跑均无新增 |
| 文档与批处理 | 独立测试程序分别通过 38 项和 67 项检查。检查数来自各自的断言计数，未把不同套件合成覆盖率 |
| 混合 PDF | 文字页和扫描页生成两张可编辑 Word 表格、带数值列的 Excel 以及两幅 PNG。核验了 `0007`、`1280.50`、`-80.00` 和中文 OCR 结果 |
| PDF 转 PPT | 两个同名输入共 5 页，单独用 Open XML 验证器检查输出无结构错误。图片比例、方向与内部关系另有检查。未在 PowerPoint 中目测生成的幻灯片 |
| 引擎集成 | 对便携包内引擎跑完含大批次的 31 次成功请求，另模拟提交途中进程退出。验证恢复、避免重复输出、修改后保留、后续批次引用保护、补填撞号与名单隔离。另测暂停、停止和继续 |
| 桌面程序 | 隐藏窗口驱动实际 Electron 程序，覆盖通知书示例重试、手动补填、归档、月报、工具搜索、历史、画布加载及小窗口横向溢出检查 |
| 模板 | 三份本地 JSON 均通过解析、导出再导入、参数编译和真实引擎示例运行 |
| 工作流桌面端 | 在安装器解压副本中导入全部三份模板。通知示例删除筛选后生成两份 PDF，另一人待核对。设为「编号等于 002」时，实际目录只生成 `002_陈鸣.pdf`，跳过两条。保存并重载后保留判断列与运算符，需重填比较值才能运行 |
| 安装包 | 安装器中的 ZIP 摘要与便携 ZIP 一致。通过其实际解压函数写到带中文和空格的临时目录。ZIP 的 354 个文件中，安装模式按设计跳过 `portable.flag`，其余逐文件核对；交付目录中的便携版核对全部 354 个文件 |

内置通知排版已在本机运行。原生 Office 适配器开发期间用单页 DOCX、XLSX 和 PPTX 分别导出过 PDF，后续修改了进程清理逻辑，最终打包版本没有重跑这组原生导出。LibreOffice 未在本机验证。

## 复测

从仓库根目录先运行 `npm ci`、`npm run engine`、`npm run build`。建议使用与开发机相同的 Node.js 24、.NET 10 SDK 和 PowerShell 7。OCR 检查需要中文简体识别组件和微软雅黑。桌面测试仅启动本地 Electron，不需要下载额外的 Chromium。测试会创建虚构数据、临时子目录和截图。

```powershell
npm test -- bin/engine/OfficeFlow.Engine.exe --large
node tests/control.cjs
npm run test:templates
npm run test:window
dotnet run --project tests/Documents/DocumentChecks.csproj -c Release
dotnet run --project tests/Batches/BatchChecks.csproj -c Release -- --engine bin/engine/OfficeFlow.Engine.exe
pwsh -File tests/Batches/VisionSmoke.ps1 -Engine bin/engine/OfficeFlow.Engine.exe
```

打包后可以独立核验自己构建的程序。安装器的检查脚本使用 Windows PowerShell 5.1 和 .NET Framework 读取当前工程构建的程序集。脚本不执行安装界面，不创建快捷方式。请勿对陌生可执行文件使用该脚本。

```powershell
npm run package
powershell.exe -NoProfile -NonInteractive -File tests/verify-package.ps1
node tests/workflow-window.cjs
node tests/window.cjs artifacts/OfficeFlow-win-x64/OfficeFlow.exe
node tests/smoke.cjs artifacts/OfficeFlow-win-x64/resources/app/bin/engine/OfficeFlow.Engine.exe --large
node tests/control.cjs artifacts/OfficeFlow-win-x64/resources/app/bin/engine/OfficeFlow.Engine.exe
```

## 仍需验证

尚未在新电脑或完全断网的系统中验收，未实际点击系统安装、创建快捷方式或验证卸载。没有做长时间并发、非中文系统、跨平台、大规模来源多样的敏感办公材料测试。正式用于工作前，请在副本上核验排版、身份、金额、页数和材料归属。
