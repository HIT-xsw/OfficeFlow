# OfficeFlow · 纸舟

Prepare individual PDF notices from a roster, organize application files by ID, and reconcile monthly reports across departments. OfficeFlow processes the straightforward rows first and leaves missing documents, duplicate IDs and conflicting amounts for review.

**Windows x64 · Simplified Chinese interface · 1.0.0-rc.1**　[简体中文](README.md) · [Templates](templates/community/README.md) · [Test record](docs/verification.md)

[Download for Windows](https://github.com/HIT-xsw/OfficeFlow/releases/tag/v1.0.0-rc.1) · [Community templates](https://github.com/HIT-xsw/OfficeFlow-Templates) · [SHA-256 checksums](https://github.com/HIT-xsw/OfficeFlow/releases/download/v1.0.0-rc.1/SHA256SUMS.txt) · [Report an issue](https://github.com/HIT-xsw/OfficeFlow/issues/new/choose)

![Three ready-to-run tasks and frequently used tools](docs/home.png)

## Choose a build

| Edition | Portable ZIP | Current-user installer |
| --- | --- | --- |
| Full, about 530 MiB, includes LibreOffice and Chinese / English OCR | [OfficeFlow-Full-win-x64.zip](https://github.com/HIT-xsw/OfficeFlow/releases/download/v1.0.0-rc.1/OfficeFlow-Full-win-x64.zip) | [OfficeFlow-Full-Setup-win-x64.exe](https://github.com/HIT-xsw/OfficeFlow/releases/download/v1.0.0-rc.1/OfficeFlow-Full-Setup-win-x64.exe) |
| Lite, about 180 MiB, optional components available separately | [OfficeFlow-Lite-win-x64.zip](https://github.com/HIT-xsw/OfficeFlow/releases/download/v1.0.0-rc.1/OfficeFlow-Lite-win-x64.zip) | [OfficeFlow-Lite-Setup-win-x64.exe](https://github.com/HIT-xsw/OfficeFlow/releases/download/v1.0.0-rc.1/OfficeFlow-Lite-Setup-win-x64.exe) |

These release candidates are unsigned. Check the source and SHA-256 digest before use. Extract the entire ZIP into a new writable local directory and run `OfficeFlow.exe`, or install into an empty folder. First use of bundled Office conversion requires additional disk space and time to unpack the component. Source archives require a build.

## Try a roster

1. Select **体验示例** on the home screen, then **开始处理**. Two people receive PDFs. One address is missing.
2. Choose **补正示例并重试** to fix the fictional record. One new document should appear. The earlier two should be reused.
3. Inspect the output before using your own files. Start with copies and a separate output folder.

[Notices](templates/notice/README.md) use CSV or XLSX and an optional DOCX template. [Application archives](templates/archive/README.md) match a roster to filenames such as `017_照片.png`. [Monthly reconciliation](templates/monthly/README.md) keeps totals in draft until conflicts and uncertain formulas are resolved.

## Build a workflow

Open **工作流** and choose **模板库** for six examples, or **新建流程** to connect tools. You can filter files, iterate over inputs, and save a reusable sequence. **打包** exports a ZIP. Recipients review the steps and select their own files before running it. See [examples](docs/templates.png), [editor rules](docs/flows.md) and the [42-tool test matrix](docs/tool-matrix.md).

![A roster filter and PDF export in the editor](docs/workflow.png)

PDF conversion produces editable paragraphs and simple tables in Word, candidate rows in Excel, or one image per slide in PowerPoint. Review OCR, especially minus signs and decimal points. Layout may vary by font and Office engine. The invoice ledger does not verify authenticity.

Files are processed locally. Selecting a component download contacts its distributor. The local database and results may contain personal data. Share a workflow export or an unused distribution archive. See [privacy](PRIVACY.md), [security](SECURITY.md) and [known limitations](docs/release.md).

## Build from source

Use Windows x64, Node.js 24, .NET 10 SDK, PowerShell 7.3+ and the included Windows PowerShell 5.1 system tools.

```powershell
npm ci
node node_modules/electron/install.js
npm run engine
npm run build
npm start
```

[Development](docs/engineering.md) · [Contributing](CONTRIBUTING.md) · [Packaging](packaging/README.md) · [Changelog](CHANGELOG.md)

Original code and templates are available under [Apache-2.0](LICENSE). [Third-party terms](THIRD_PARTY.md) apply separately.
