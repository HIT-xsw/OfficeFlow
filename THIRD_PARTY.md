# 纸舟的第三方组件与许可文本

安装版和便携版可在 `resources/app/dist/licenses/INDEX.txt` 查找组件名称、版本、来源和对应的本地文本。机器可读清单 `index.json` 还记录包完整性元数据、文本 SHA-256 及可用的上游仓库和提交。Electron 自带的 `LICENSE` 与 `LICENSES.chromium.html` 位于应用程序根目录，清单用相对路径引用，避免重复复制。

## 覆盖范围

- 前端按 `package-lock.json` 中已安装且未标为仅开发的包收集，包括 React、React Flow、Lucide 及传递依赖。这是保守清单，可能包括类型包，不能据此认定每一行代码均已进入前端产物。
- 桌面运行时按实际 Electron 发行包登记，Chromium 所带第三方组件请查看根目录的公告。
- 引擎以发布产物 `OfficeFlow.Engine.deps.json` 为准，按 NuGet 版本读取包声明、许可文件和通知。Windows 自包含 .NET 另附 SDK 随附的 Microsoft .NET Library 条款及第三方通知，参见 [.NET 许可说明](https://github.com/dotnet/core/blob/main/license-information.md)。
- 当前有些 NuGet 包仅声明许可表达式。脚本内保存 [PDFsharp 6.2.4](https://github.com/empira/PDFsharp/blob/v6.2.4/LICENSE)、[EF Core 10.0.5](https://github.com/dotnet/efcore/blob/v10.0.5/LICENSE.txt) 和 [Apache License 2.0](https://www.apache.org/licenses/LICENSE-2.0.txt) 原文与校验值。PdfPig 和 SQLitePCLRaw 采用 Apache 标准文本，包作者和已有版权声明见清单。标准文本不替代项目特有的 NOTICE，升级或对外分发前应再次核对。PdfPig 项目致谢 [Apache PDFBox](https://pdfbox.apache.org/) 团队。
- Windows 的 OCR、PDF 渲染、PowerShell 和系统 SQLite 由操作系统提供。机器上可选安装的 Microsoft Office 与 LibreOffice 不随本清单复制，安装包也不包含其许可授权。实际可用性取决于本机环境。

## 生成与核验

在项目根目录依次完成前端构建和 Windows x64 自包含引擎发布，保留 NuGet 缓存、`engine/obj/project.assets.json` 和对应 SDK。随后执行 `node packaging/notices.cjs`，再制作安装或便携包。脚本只读取本地文件，默认写到 `dist/licenses/`。再次运行前端构建会清理该目录，需要重新生成。

打包前应核对清单中的本地文件和根目录两份公告。新增运行时、模型、字体、工具或手工复制的原生文件需单独登记来源和许可。此清单是构建记录，不能替代对最终安装内容的逐项审核。
