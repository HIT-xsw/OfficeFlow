# 纸舟 OfficeFlow

把一张名单变成每人一份的通知书，把散落的报名材料按编号打包，或把多个部门交回的月报汇成一张可核对的表。纸舟先处理能确定的记录，让你集中处理缺件、重复编号和金额冲突。

**Windows x64 · 简体中文 · 1.0.0-rc.1 候选版**　[English](README.en.md) · [使用示例](templates/README.md) · [工作流](docs/flows.md) · [本机验收记录](docs/verification.md)

[下载 Windows 版](https://github.com/HIT-xsw/OfficeFlow/releases/tag/v1.0.0-rc.1) · [社区模板库](https://github.com/HIT-xsw/OfficeFlow-Templates) · [SHA-256 校验值](https://github.com/HIT-xsw/OfficeFlow/releases/download/v1.0.0-rc.1/SHA256SUMS.txt) · [报告问题](https://github.com/HIT-xsw/OfficeFlow/issues/new/choose)

![纸舟工作台，含三种常用任务和八个常用工具](docs/home.png)

## 选哪个版本

| 使用场景 | 便携版，解压后运行 | 安装版，仅当前用户 |
| --- | --- | --- |
| 离线办公、处理扫描件、电脑没有 Office | [OfficeFlow-Full-win-x64.zip](https://github.com/HIT-xsw/OfficeFlow/releases/download/v1.0.0-rc.1/OfficeFlow-Full-win-x64.zip) | [OfficeFlow-Full-Setup-win-x64.exe](https://github.com/HIT-xsw/OfficeFlow/releases/download/v1.0.0-rc.1/OfficeFlow-Full-Setup-win-x64.exe) |
| 先试用基础工具、已有 Office、以后再加组件 | [OfficeFlow-Lite-win-x64.zip](https://github.com/HIT-xsw/OfficeFlow/releases/download/v1.0.0-rc.1/OfficeFlow-Lite-win-x64.zip) | [OfficeFlow-Lite-Setup-win-x64.exe](https://github.com/HIT-xsw/OfficeFlow/releases/download/v1.0.0-rc.1/OfficeFlow-Lite-Setup-win-x64.exe) |

完整版约 530 MiB，随附 LibreOffice 转换组件和中英文 OCR。轻量版约 180 MiB，可在「组件与版本」中确认下载或离线导入。两版都能试跑三个内置场景，无需登录。当前候选包未签名，使用前请检查来源和 [SHA-256](packaging/README.md)。源码 ZIP 需要自行构建。

便携版请解压到可写的本地目录，保留完整文件夹，双击 `OfficeFlow.exe`。首次启用内置 Office 转换时需留出展开组件的时间和空间。一次只安装一份，升级请使用新目录。安装及回退方法见[发行说明](docs/release.md)。

## 用三行名单试一次

1. 在工作台点「体验示例」，再点「开始处理」。林知夏和陈鸣各得到一份 PDF，方圆缺少报到地点，出现在待核对列表。
2. 点「补填本行」，填写「东楼 302 室」后再运行。也可使用「补正示例并重试」。这次应新增 1 份，复用 2 份。
3. 打开结果目录，对照三份 PDF。补填只作用于本次处理。处理真实文件前先用副本试排，结果放在单独的空目录。

| 现成场景 | 准备材料 | 核对重点 |
| --- | --- | --- |
| [批量通知书](templates/notice/README.md) | XLSX 或 CSV 首行写编号、姓名、单位、报到地点。可选带 `{{姓名}}` 等字段的 DOCX 模板 | 逐人生成 PDF。检查缺值、重复编号与意外分页 |
| [报名材料归档](templates/archive/README.md) | 名单和附件目录，如 `017_照片.png`、`017_申请表.pdf` | 按编号归档 ZIP，核对缺件、同类冲突与无主附件 |
| [月报汇总](templates/monthly/README.md) | 多张带单据编号、部门、项目和金额的表格 | 退款计负，金额冲突和未确认公式待核，未解决时只出草稿 |

## 把常用操作连起来

在「工作流」里选择「模板库」，或点「新建流程」拖入工具。例如，先挑出 TXT 文件，再批量重命名、按类型分类、打包。连接顺序决定执行顺序。预览配置后手动开始。点「打包」可分享离线 ZIP，同事导入后自行选择文件和输出位置。

![工作流画布中按姓名列筛选，逐人填写通知并生成 PDF](docs/workflow.png)

- **42 个工具**含上述三个场景。按 `Ctrl+K` 搜索。查看[逐项测试](docs/tool-matrix.md)、[文档与图片处理](docs/documents.md)、[表格、发票与扫描件](docs/data.md)。
- **6 个离线模板**含场景示例、扫描件装订、文档转 PDF 合订和逐页图片打包。查看[模板库截图](docs/templates.png)、[独立社区模板库](templates/community/README.md)和[编排规则](docs/flows.md)。
- **恢复和撤销**可在「任务记录」中操作。撤销把经核对的成品移到结果目录下的 `.officeflow-undo`，保留已改动或有其他批次引用的文件。清除记录会失去恢复入口。

## 使用前应了解

PDF 转 Word 生成可编辑段落和简单表格，转 Excel 保留候选明细及位置，转 PPT 按页生成图片式幻灯片。扫描件的负号、小数点和编号尤其需要人工核对。发票台账不提供验真。Word、Excel 和 PPT 的内置转换与本机 Microsoft Office 可能出现[字体及分页差异](docs/office-matrix.md)。

文件在本机处理。任务数据库和输出可能含路径、补填内容与个人信息。分享时请使用导出的模板包，避免分享运行过的程序目录。详见[隐私说明](PRIVACY.md)与[安全反馈](SECURITY.md)。

## 从源码运行

在 Windows x64 上准备 Node.js 24、.NET 10 SDK、PowerShell 7.3 或更高版本。使用仓库根目录，在 PowerShell 中执行以下命令。

```powershell
npm ci
node node_modules/electron/install.js
npm run engine
npm run build
npm start
```

[工程结构](docs/engineering.md) · [测试与贡献](CONTRIBUTING.md) · [打包](packaging/README.md) · [变更记录](CHANGELOG.md) · [发布检查](docs/release.md)

项目自有代码与模板采用 [Apache-2.0](LICENSE)。第三方代码、运行时和可选组件分别适用其[各自条款](THIRD_PARTY.md)。
