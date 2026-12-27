# Windows x64 构建与校验

## 准备

在 Windows x64 的短路径下检出完整仓库，使用 Node.js 24 x64、.NET 10 SDK、PowerShell 7.3+。打包还会调用 Windows PowerShell 5.1 和系统 .NET Framework 4.x 的 64 位 C# 编译器。保留 NuGet 缓存和 `engine/obj/project.assets.json`，供打包时生成第三方信息。构建机首次安装依赖和获取组件需要联网，使用发行包无需预装开发套件。

```powershell
npm ci
node node_modules/electron/install.js
npm run engine
npm run build
node --experimental-strip-types tests/workflow-model.mjs
node --experimental-strip-types templates/verify.mjs
pwsh -NoProfile -File .github/check-local.ps1
```

## 两种构建

以下命令从项目根目录运行。设置 `OFFICEFLOW_RELEASE` 后，目录为 `artifacts/rc/lite` 及 `artifacts/rc/full`。未设置时写入 `artifacts/lite` 和 `artifacts/full`。如目录中已有同名成品，打包会停止。请备份旧版并改用新工作副本，特别留意已运行过的 `UserData`。

```powershell
$env:OFFICEFLOW_RELEASE='1'
npm run package
pwsh -NoProfile -File .github/check-lite.ps1 -Artifacts artifacts/rc/lite
npm run components
npm run package:full
```

- 只做轻量版可省略最后两步。打包本身不下载可选组件。首次准备完整组件时，`npm run components` 根据[固定清单](../desktop/components.cjs)把原版 LibreOffice MSI、Tesseract WASM 核心和简体中文、英文两个识别文件下载到 `components/packs`。用 `OFFICEFLOW_PACKS` 可指定已备好的绝对路径。相同目录也可供轻量版离线导入。
- 生成前复核原始文件 SHA-256。重建前端会重置 `dist`，之后须通过打包命令重建公告。`resources/app/dist/licenses` 提供来源目录、许可文本、组件及 SHA-256。另保留 Electron 根目录公告和 LibreOffice 原版分发文件。
- 每版生成 `OfficeFlow-win-x64` 目录、对应 ZIP、`OfficeFlow-Setup-win-x64.exe` 和 `OfficeFlow-SHA256SUMS.txt`。安装器在新目录提取同一份 ZIP，跳过 `portable.flag`。打包脚本不负责签名。

## 本机构建验收

只对自己构建的安装器运行反射测试。脚本使用 Windows PowerShell 5.1 调用真实提取方法，在新目录比对内容，不进入安装向导，也不写快捷方式。

```powershell
foreach ($v in 'lite','full') {
    $dir = "artifacts/rc/$v"
    powershell.exe -NoProfile -NonInteractive -File tests/verify-package.ps1 -Directory $dir
    if ($LASTEXITCODE) { throw "解包检查失败 $v" }
    node tests/desktop-release.cjs "$dir/OfficeFlow-win-x64/OfficeFlow.exe" $v
    if ($LASTEXITCODE) { throw "桌面检查失败 $v" }
    pwsh -File tests/release-engine.ps1 -Engine "$dir/OfficeFlow-win-x64/resources/app/bin/engine/OfficeFlow.Engine.exe"
    if ($LASTEXITCODE) { throw "引擎检查失败 $v" }
}
node tests/workflow-pipeline.cjs artifacts/rc/lite/OfficeFlow-win-x64/OfficeFlow.exe
node tests/window.cjs artifacts/rc/full/OfficeFlow-win-x64/OfficeFlow.exe
node tests/full-offline.cjs artifacts/rc/full/OfficeFlow-win-x64/OfficeFlow.exe
```

最后一项会在隔离配置中通过 Windows Installer 展开 LibreOffice 组件并导出示例 PDF。还可传入含有 0007、1280.50 和 -80.00 的虚构测试 PNG 作为第二个参数，增加离线 OCR 检查。程序内的网络拦截只针对测试 Electron 会话。物理断网和安装体验另按[实机表](../docs/field-test.md)检查。

## 归集候选文件

在独立 Git 工作副本确认受测的构建与当前提交一致。保持源码目录干净，从项目根目录执行以下命令。脚本比对两种版本和构建摘要，复制到新的发布目录，以当前 Git 提交归档源码与社区模板，并列出六个文件的摘要。它不会创建标签、上传或通知任何人。

```powershell
pwsh -File packaging/collect.ps1 -Artifacts artifacts/rc
```

进入新目录后，可用 PowerShell 核对下载的文件。请从可信来源获得相同版本的校验清单。校验值只能用于比对内容，无法证明发布者身份。

```powershell
Get-Content -LiteralPath ./SHA256SUMS.txt | ForEach-Object {
    if ($_ -notmatch '^([a-f0-9]{64})  (OfficeFlow-[A-Za-z0-9.-]+)$') { throw '校验清单格式错误' }
    $file = $Matches[2]
    $expected = $Matches[1]
    if ((Get-FileHash -LiteralPath $file -Algorithm SHA256 -ErrorAction Stop).Hash -ne $expected) {
        throw "文件校验失败 $file"
    }
    Write-Output "通过 $file"
}
```

对外分发前逐版核对[第三方条款](../THIRD_PARTY.md)、[隐私说明](../PRIVACY.md)、[验收结果](../docs/verification.md)和[发布清单](../docs/release.md)。
