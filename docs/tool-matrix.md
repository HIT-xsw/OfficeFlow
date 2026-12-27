# 42 个工具的本机调用检查

## 2026-12-27 最终候选引擎验证记录

在 Windows x64、Node.js 24.11.0 和隔离的 LibreOffice 26.8.4.1 上，以 `bin/engine/OfficeFlow.Engine.exe` 为目标分三组重跑。**42 个动作共 84 次调用全部达到脚本预期，0 项跳过，0 项失败。** 三组均核对了测试源件的 SHA-256，内容保持不变。

| 组别 | 动作数 | 直接调用 | 执行器调用 |
| --- | ---: | ---: | ---: |
| 无需 LibreOffice | 38 | 38 通过 | 38 通过 |
| DOCX 转 PDF、PPT 逐页图片 | 2 | 2 通过 | 2 通过 |
| DOC 升级、PPT 长图 | 2 | 2 通过 | 2 通过 |

首次使用旧候选引擎 `bin/rc` 时，四项 LibreOffice 工具均未得到预期转换文件。缩短转换临时路径后的 `bin/rc2` 已通过复测。此次再对最终 `bin/engine` 逐项验证，四项转换均在两条路径下得到预期文件。另读取本次输出 PNG 的尺寸，两条路径各生成两张 1356 × 1920 像素的逐页图和一张 904 × 2560 像素的长图。此机每次用独立配置启动并转换约需一分钟。

本次 Word 漏填检查命中 4 处，PDF 转 Excel 对通知正文生成 1 份候选表并标记 18 项待核对。脚本把这些预期核对状态与工具崩溃、输出丢失分开计数。最初的合并 PDF 已压缩，工具按设计不另存。补充未压缩内容流后，两条路径都生成了比原件更小的 PDF。

下列摘要限定本次结果适用的构建。新构建仍需复测，不能据此认定已完成安装版、绿色版或真实 Microsoft Office 的全部验收。

| 文件 | SHA-256 |
| --- | --- |
| `bin/engine/OfficeFlow.Engine.exe` | `20539672c21ccd7324bc39797e76bc10111c3bd71b84c87a6b0f08b60fd0144c` |
| `bin/engine/OfficeFlow.Engine.dll` | `86e691e50e9f5041c67c339de82c3a020bc4bd282d1447304c2541b7cab271da` |
| `desktop/runner.cjs` | `8167cec56099aff7fb3cda5d2662a24a6e8e887db7a7d6c4da20eb9b5b69343f` |
| `desktop/tools.json` | `3af018abd7b2f20290b1bf95c3ed042d5f55ca1eb772768946599a84b0b1ecc6` |
| `tests/tool-matrix.cjs` | `d386b5923bfaee22054b02fcb144df82b6c3712f094727d0b74afd2bbc5ab04a` |

## 范围

`tests/tool-matrix.cjs` 遍历桌面端 `desktop/tools.json` 的工具标识，要求测试清单和目录完全相同。对每项动作使用相同输入、参数和两份独立输出目录，分别执行下面两条路径。

1. 将 `op=run` 的请求送入已发布的 `OfficeFlow.Engine.exe`。
2. 使用桌面端 `desktop/runner.cjs` 的 `execute` 校验工具和文件类型，记录输入摘要，再调用同一个引擎。两次使用不同的输出目录。

每项检查批次状态、生成文件名、待核对和已跳过数量。PDF 与图片检查文件头，Office 文档检查 ZIP 主部件。文字替换、字体、发票和 PPT 合并另查具体内容。脚本重新计算测试输入的 SHA-256，核对未被改动。使用程序生成的演示名单、虚构单据、项目公开图标副本和新生成的 PDF、PPTX。旧版 DOC 样本由隔离运行的 LibreOffice 从虚构模板导出，检查 OLE 文件头后再测试升级。

这是工具级集成检查。真实画布编排、执行器向下游传递文件和拒绝非法请求见 [工作流测试](flows.md)。转换质量仍应另查字体、分页、公式、图片颜色和识别文字。不涉及 Microsoft Office 原生导出、线上服务或真实用户文件。

## 运行方法

在 Windows x64、Node.js 24 及已安装项目依赖的源码目录中运行。**请显式指定最终候选引擎 `bin/engine/OfficeFlow.Engine.exe`**。脚本省略参数时会优先查找旧的 `bin/rc2`、`bin/rc`，之后才是 `bin/engine`。也可通过 `OFFICEFLOW_ENGINE_DIR` 自定义默认目录。脚本开头打印引擎 DLL 和桌面执行器的 SHA-256，留存结果时建议一并记录。

如果本机隔离展开的 LibreOffice 位于相邻的 `lo` 目录，完整检查可用下列命令。其他位置需替换为本机实际的程序路径。

```powershell
$env:OFFICEFLOW_SOFFICE = (Resolve-Path ../lo/program/soffice.exe).Path
node tests/tool-matrix.cjs bin/engine/OfficeFlow.Engine.exe
```

未设置 `OFFICEFLOW_SOFFICE` 时，四个依赖 LibreOffice 的工具会标为 `SKIP`。也可像本次实测一样，把 42 项分成三组独立运行，三组均沿用前面的环境变量。

```powershell
$ids = (Get-Content desktop/tools.json -Raw -Encoding UTF8 | ConvertFrom-Json).tools.PSObject.Properties.Name |
  Where-Object { $_ -notin 'officePdf','officeUpgrade','pptImages','pptLong' }
node tests/tool-matrix.cjs bin/engine/OfficeFlow.Engine.exe @ids
node tests/tool-matrix.cjs bin/engine/OfficeFlow.Engine.exe officePdf pptImages
node tests/tool-matrix.cjs bin/engine/OfficeFlow.Engine.exe officeUpgrade pptLong
```

设置 `OFFICEFLOW_TEST_DIR` 时请指向已存在、可写的测试目录。测试默认在系统临时目录新建唯一子目录，覆盖子进程内的 TEMP、TMP、APPDATA 和 LOCALAPPDATA。每个 LibreOffice 实例使用独立配置。结束时仅清理本次创建的子目录。运行中按动作打印结果，失败时返回非零退出码。保留日志时请检查是否带有本机目录。

## 验收要点

下表中的份数按每条路径分别计算。核对状态是刻意保留的业务分支。

| 范围 | 工具标识 | 样本与预期 |
| --- | --- | --- |
| 三个内置场景 | `notice`、`archive`、`monthly` | 通知生成 2 份，1 人缺地点。归档 1 个 ZIP 和 1 份清单，2 人待核对。月报生成核对表和草稿，2 行冲突。 |
| 表格 | `merge`、`compare`、`sheetClean`、`sheetSplit`、`sheetCheck`、`invoice` | 两份 CSV 含重复编号及变更字段。按每份 1 行拆成 2 份。发票台账包含虚构的 20 位号码。 |
| PDF 页面 | `pdfMerge`、`pdfSplit`、`pdfPages`、`pdfRotate`、`pdfCompress`、`pdfWatermark` | 两份通知合并为 2 页，再逐页拆分、反向选页、第 2 页旋转、加水印。另用无压缩页面内容流验证体积实际下降。 |
| PDF 转换和文字 | `pdfImages`、`pdfWord`、`pdfExcel`、`pdfPpt`、`ocr` | 逐页生成 2 张 PNG，另生成 DOCX、候选 XLSX、图片式 PPTX 和 TXT。通知正文没有规则表格，Excel 的待核对行不能视为已确认数据。 |
| Word | `replace`、`wordStyle`、`wordCheck` | 在示例模板中替换标题并验证新文本，统一 Normal 样式。漏填检查应报告未替换占位符，不生成文档。 |
| PPT | `pptAssets`、`pptText`、`pptMerge`、`pptSplit`、`pptFont` | PDF 转出的两页图片式课件另加入一段虚构文字。提取素材和标题，合并为 4 页，拆分为 2 份，核对字体设定。 |
| LibreOffice | `officePdf`、`officeUpgrade`、`pptImages`、`pptLong` | DOCX 转 PDF，二进制 DOC 升级为 DOCX，两页课件导出 2 张 PNG 或 1 张长图。 |
| 图片与水印 | `imagesPdf`、`photo`、`resize`、`imageWatermark`、`recipientMark` | 用公开图标副本生成 PDF、证件照尺寸的技术样张、缩放图和水印图。收件名单应生成 2 份个性化文件。 |
| 文件 | `rename`、`classify`、`duplicates`、`zip`、`groupZip` | 处理 CSV、PNG 与一份相同内容的副本，检查命名、分类和查重清单。按组名前缀应生成 2 个 ZIP。 |
