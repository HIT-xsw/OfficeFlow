# 参与 OfficeFlow

当前工作树为 1.0.0-rc.1 候选版。项目权利人仍须确认 [许可候选稿](LICENSE) 及公开发布决定。请确保拟提供的代码、文档、字体和样例有可核实的来源。对外提交材料前应确认授权与贡献条款。

## 最小复现

请以虚构 CSV、空白文档或自行绘制的图片复现。报告写明 Windows 版本、纸舟版本、引擎、最少步骤、预期结果以及实际差异。敏感问题请走[安全反馈](SECURITY.md)。模板的结构和示例要求见[模板贡献指南](templates/CONTRIBUTING.md)。

## 开发环境

Windows x64、Node.js 24、.NET 10 SDK、PowerShell 7.3 或更高版本。Windows PowerShell 5.1 负责部分系统转换。完整文档回归需要等线、黑体或楷体等受支持的中文字体，WinRT OCR 专项另需简体中文和英文识别组件。先在干净的工作副本执行以下命令。

~~~powershell
npm ci
node node_modules/electron/install.js
npm run build
npm run engine
node --experimental-strip-types tests/workflow-model.mjs
node --experimental-strip-types templates/verify.mjs
pwsh -NoProfile -File .github/check-local.ps1
~~~

构建会访问依赖仓库并下载锁定的 Electron 二进制。测试脚本在新建的临时目录中编译测试项目、写入虚构材料和引擎日志，打印路径以便复查。缺少受支持的中文字体时会警告并跳过依赖字体的检查。使用 -DataOnly 可只跑表格、归档与月报。可用 -Engine 指定独立引擎，-PackageSource 指定本地 NuGet 源。请勿指向正在使用的用户资料目录。

### OCR 与票据专项

仅在具备测试依赖的本地环境运行。脚本会创建独立测试目录，输出修正前的质量指标和核对后的文件。详细口径见[数据工具验收](docs/data.md)。

~~~powershell
$engine = (Get-Item bin/engine/OfficeFlow.Engine.exe).FullName
pwsh -File tests/Batches/InvoiceSmoke.ps1 -Engine $engine
pwsh -File tests/Batches/VisionSmoke.ps1 -Engine $engine
pwsh -File tests/Batches/VisionQuality.ps1 -Engine $engine
~~~

测试本地 Tesseract 时，把 OFFICEFLOW_NODE 指向可信 Node.js 可执行文件，OFFICEFLOW_OCR 指向已核验的三个 OCR 文件所在目录，再给 VisionQuality.ps1 加 -Language offline。扫描样例的识别偏差和人工更正分开报告。不要用预填答案冒充识别结果。

## 构建与核对

轻量版依次运行 npm run package、pwsh -File .github/check-lite.ps1、安装包提取校验和桌面工作流测试，具体命令见[打包说明](packaging/README.md)。输出位于 artifacts/lite。打包要求不存在上次同名产物，遇到冲突请换工作副本或先备份，特别注意便携目录中的 UserData。CI 不生成完整版，不下载附加 OCR 模型或 LibreOffice，不上传成品或发布 Release。

变更协议时一并更新调用方、模板和隔离回归。涉及文件写入时验证输入未改、输出不覆盖、重跑不重复、撤销保留手改文件。新增依赖或模型需同步核对锁文件、来源、摘要、许可和上游公告，见[第三方清单](THIRD_PARTY.md)。

提交说明应包含用户可见变化、测试命令、通过和未覆盖的环境。请勿提交 node_modules、二进制发行包、真实办公数据、诊断原件、密钥或用户目录。
