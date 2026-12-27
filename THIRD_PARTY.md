# 纸舟 OfficeFlow 第三方组件

1.0.0-rc.1 使用的第三方条款各自独立。项目根目录的 LICENSE 适用于 OfficeFlow 自有代码与模板，采用 Apache-2.0。下列清单记录已查到的文件和公开来源，供构建与人工复核。

## 在发行包中查找

应用根目录的 LICENSE 属于 Electron，LICENSES.chromium.html 是 Chromium 所附公告。其余材料位于 resources/app/dist/licenses 目录。该目录内也有名为 LICENSE 的文件，内容是项目的 Apache-2.0 许可文本。

| 文件 | 用途 |
|---|---|
| INDEX.txt、index.json | 生产依赖及传递依赖来源、版本、许可文件映射和 SHA-256。Electron 两个文本通过相对路径指向根目录 |
| NOTICE | PdfPig 和 SQLitePCLRaw 专项公告，Tesseract 构建子模块条款，WebP 专利公告，LibreOffice 对应源码说明和 MPL 2.0 文本 |
| Apache-2.0.txt | 通用 Apache-2.0 原文，适用于相应上游组件 |
| components.json | 轻量版或完整版标记，以及可选组件的下载地址、版本与摘要。列出组件不表示它已随当前版本打包 |
| THIRD_PARTY.md、PRIVACY.md | 核对范围与本地资料说明 |

## 基础程序

使用本地构建样本运行 node packaging/notices.cjs 得到 38 条记录和 43 个许可文本引用，其中 npm 有 28 项、Electron 桌面运行时 1 项、NuGet 8 项、自包含 .NET 运行时 1 项。数量随锁文件和发布内容变化，实际安装内容以本次生成的清单为准。组件包和下列专项公告另行登记。

- 前端按 package-lock.json 中已安装的生产包收集。包含 React、React Flow、Lucide、[fflate 0.8.4](https://www.npmjs.com/package/fflate/v/0.8.4) 等。fflate 由 Arjun Barrett 等开发，使用 [MIT 许可](https://github.com/101arrowz/fflate/blob/master/LICENSE)，本地清单已复制随包文本。生产依赖树可能含类型包，未按前端打包器的逐行裁剪结果计数。
- 桌面按实际 Electron 发行版登记，[Electron 许可证](https://github.com/electron/electron/blob/main/LICENSE) 与 Chromium 公告取自二进制分发目录。仅用于编译和测试的 Vite、TypeScript、Playwright 等工具不计入发布依赖。
- .NET 按自包含发布目录的 OfficeFlow.Engine.deps.json、NuGet 归档和 .nuspec 检查。Windows 运行时另附对应 SDK 的 Microsoft .NET Library 条款和第三方通知，见 [.NET 许可说明](https://github.com/dotnet/core/blob/main/license-information.md)。缺少单独文本的包按精确版本补入 [PDFsharp 6.2.4](https://github.com/empira/PDFsharp/blob/v6.2.4/LICENSE)、[Microsoft.Data.Sqlite.Core 10.0.5](https://github.com/dotnet/efcore/blob/v10.0.5/LICENSE.txt) 和 [Apache License 2.0](https://www.apache.org/licenses/LICENSE-2.0.txt) 正文。
- [PdfPig 0.1.16](https://www.nuget.org/packages/PdfPig/0.1.16) 的 NuGet 元数据指向提交 a7bb3566。除 Apache-2.0 正文，另从[该提交的 NOTICES.txt](https://github.com/UglyToad/PdfPig/blob/a7bb35662bbbf405efddad50aedc9bcdcf515afc/NOTICES.txt) 收录 PDFBox、FontBox、Adobe Glyph List 与 Zapf Dingbats 署名。
- [SQLitePCLRaw.core](https://www.nuget.org/packages/SQLitePCLRaw.core/2.1.11) 与 [provider.winsqlite3](https://www.nuget.org/packages/SQLitePCLRaw.provider.winsqlite3/2.1.11) 均为 2.1.11、Apache-2.0。Copyright 2014-2024 SourceGear, LLC。已另收录[对应版本的 NOTICE.TXT](https://github.com/ericsink/SQLitePCL.raw/blob/v2.1.11/NOTICE.TXT)。上游通知包含多个变体的条款。本项目使用 Windows 自带的 winsqlite3。
- Windows PDF 渲染、WinRT OCR、PowerShell、系统字体和可选的 Microsoft Office 由用户环境提供。其可用性和使用条件取决于具体系统和安装。若增加随包字体、编解码器或其他原生文件，需另行核对。

## 可选组件与完整版

完整版从 resources/app/packs 提供下列四个文件。轻量版可按需导入或经确认下载。下列 SHA-256 按实际交付字节计算，模型取压缩文件，LibreOffice 取未改动的原始 MSI。

| 文件 | SHA-256 |
|---|---|
| tesseract-core-lstm.wasm.js | 775a35df6f2ae100e02609443e6bd5cafcd07983dd6175454ca4a432a7730687 |
| chi_sim.traineddata.gz | b8a23f10c7de500891eb458a8adc9cc58ab7f242f08b7d149f5e9aea4ad5db7c |
| eng.traineddata.gz | 45b4cb346724ac1774f1c36f42f182b887bcdb28ebe63e6fff90ac41f3fcff91 |
| LibreOffice_26.8.4_Win_x86-64.msi | ee44cbdb322e78eb730ccc4f6a3363443f71918b8ac7970dd3297a44da4588db |

### Tesseract

[tesseract.js-core 6.1.2](https://www.npmjs.com/package/tesseract.js-core/v/6.1.2) 标注 Apache-2.0。此处使用 LSTM WebAssembly 构建。依据[对应构建脚本](https://github.com/naptha/tesseract.js-core/blob/3d12e9b2d4e0e9e64bd0793e2c55b2d8f6404884/build.sh)和[子模块快照](https://github.com/naptha/tesseract.js-core/tree/3d12e9b2d4e0e9e64bd0793e2c55b2d8f6404884/third_party)，NOTICE 收录 Tesseract、Leptonica、giflib、libjpeg、libpng、libtiff、libwebp、OpenLibm 和 zlib 的许可或对应文本指引。This software is based in part on the work of the Independent JPEG Group. 未独立重编译 WASM 核对每一个链接对象。

模型来自 [@tesseract.js-data/chi_sim 1.0.0](https://www.npmjs.com/package/@tesseract.js-data/chi_sim/v/1.0.0) 和 [@tesseract.js-data/eng 1.0.0](https://www.npmjs.com/package/@tesseract.js-data/eng/v/1.0.0) 中的 4.0.0_best_int。根据[上游版本说明](https://github.com/naptha/tessdata/blob/gh-pages/README.md)，这是 [Tessdata Best](https://github.com/tesseract-ocr/tessdata_best) 的整数化版本，4.0.0-fast 是另一套数据。两个 npm 清单声明 MIT，署名 Balearica、jeromewu，包内未找到独立的 MIT 文件。[分发仓库许可](https://github.com/naptha/tessdata/blob/gh-pages/LICENSE)及[模型仓库许可](https://github.com/tesseract-ocr/tessdata_best/blob/main/LICENSE)均为 Apache-2.0。NOTICE 分开列出 npm 包声明与数据许可，未将 MIT 元数据套用到模型。再分发时请保留上游署名并核对模型和编译依赖各自适用的条款。

### LibreOffice

原版 MSI 由 The Document Foundation 提供，其 SHA-256 与[官方镜像清单](https://download.documentfoundation.org/libreoffice/stable/26.8.4/win/x86_64/LibreOffice_26.8.4_Win_x86-64.msi.mirrorlist)一致。纸舟通过 Windows Installer 在独立组件目录展开，另行启动 soffice.exe。LibreOffice 与 The Document Foundation 的名称及商标归各自权利人，项目未获官方背书。

[上游许可说明](https://www.libreoffice.org/about-us/licenses/)列出 MPL 2.0、Apache-2.0 来源及其他第三方条款。请保留 MSI 和展开目录内的许可、公告及相关文件，可通过 LibreOffice 帮助菜单查看许可信息。对应版本的完整源码入口为 [26.8.4 官方源包目录](https://download.documentfoundation.org/libreoffice/src/26.8.4/)，包含 [26.8.4.1 主源码](https://download.documentfoundation.org/libreoffice/src/26.8.4/libreoffice-26.8.4.1.tar.xz)、词典、帮助、翻译及签名。对外提供二进制前需核对[对应源码可用性和通知条款](https://www.mozilla.org/en-US/MPL/2.0/#distribution-of-executable-form)，版本退役后仍需保持有效的源码获取方式。

## 构建复核

先构建前端与 Windows x64 自包含引擎。保留 NuGet 缓存、engine/obj/project.assets.json、对应 SDK 及 npm 锁文件。重新构建前端会清空 dist 目录，打包前须重新生成许可清单。npm run package 生成轻量版，打包阶段补入根目录公告及组件清单。请在真实分发目录核验 INDEX.txt、index.json、components.json、NOTICE、Electron 根目录文本以及各文件摘要。清单不代表已经进行法律审查或批准公开分发。
