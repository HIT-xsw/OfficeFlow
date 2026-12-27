# 纸舟 OfficeFlow 社区模板库

[下载纸舟 Windows 版](https://github.com/HIT-xsw/OfficeFlow/releases/tag/v1.0.0-rc.1) · [主项目](https://github.com/HIT-xsw/OfficeFlow) · [独立模板仓库](https://github.com/HIT-xsw/OfficeFlow-Templates)

内含可直接导入的 ZIP、可审阅的 JSON、目录清单、离线校验器和 Pull Request 检查配置。ZIP 和多步流程要求纸舟 1.0.0-rc.1 或更高版本。纸舟 0.1.0 只支持下表前三个场景的旧版 JSON，请选择对应的「查看 JSON」链接下载。

## 选择模板

在 GitHub 打开相应 ZIP，点击 **Download raw file**。在纸舟的「工作流」页点击「导入」，直接选择下载的 ZIP。载入后先看步骤、条件和所需组件，再点「配置运行」。模板不会自动读取你的名单或开始处理。

| 任务 | 离线包 | 先读源码 | 输入与结果 |
| --- | --- | --- | --- |
| 批量通知 | [下载 ZIP](packages/notice.v1.officeflow.zip) | [查看 JSON](sources/notice.officeflow.json) | 用「载入示例」生成三人名单。两份通知成功，第三人缺报到地点。 |
| 报名归档 | [下载 ZIP](packages/archive.v1.officeflow.zip) | [查看 JSON](sources/archive.officeflow.json) | 示例中两个人同名。编号 001 归档，017 缺照片，026 申请表重复。 |
| 月报汇总 | [下载 ZIP](packages/monthly.v1.officeflow.zip) | [查看 JSON](sources/monthly.officeflow.json) | 示例两份月报含退款和冲突单据，草稿净额 1,280.50 元。 |
| 扫描件装订 | [下载 ZIP](packages/scan-packet.v1.officeflow.zip) | [查看 JSON](sources/scan-packet.officeflow.json) | 选择照片，按顺序合成 PDF 并加文字水印。发出前检查方向、水印和页数。 |
| 文档转 PDF 合订 | [下载 ZIP](packages/document-bundle.v1.officeflow.zip) | [查看 JSON](sources/document-bundle.officeflow.json) | 选择多份 DOCX、XLSX、PPTX，先转换再合并。需 Office 组件或对应本机应用。 |
| 逐页图片打包 | [下载 ZIP](packages/page-images.v1.officeflow.zip) | [查看 JSON](sources/page-images.officeflow.json) | 将 PDF 每一页转为 PNG，再按批次打成 ZIP。 |

前三个包额外含虚构 CSV 和预期结果，便于查看。应用通过「载入示例」在本机生成配套材料，不会从 ZIP 自动载入业务文件。自填关键词、水印文字、姓名、目录与实际模板需要每次运行前重新确认。

## 贡献流程

1. 用纸舟编辑工作流，分别点「导出」和「打包」。在空输出目录导入 ZIP，用两三条**从零虚构**的记录试跑。检查一条应成功的记录和一条应拦截、跳过或复核的记录。
2. 取一个简短、唯一的小写英文代号，如 `training-packet`。把流程命名为 `sources/training-packet.officeflow.json`，离线包命名为 `packages/training-packet.v1.officeflow.zip`。ZIP 只改文件名，不重新压缩。
3. 在 [catalog.json](catalog.json) 的 `templates` 数组添加一条。参照邻近条目给出标题、分类、步骤、输入、输出和版本，文件路径与上一步保持一致。用 PowerShell 计算摘要。

   ```powershell
   (Get-FileHash -Algorithm SHA256 -LiteralPath packages/training-packet.v1.officeflow.zip).Hash.ToLowerInvariant()
   ```

4. 在独立仓库根目录执行 `node validate.mjs`，需要 Node.js 24，无需安装依赖。提交 Pull Request，按表单说明本机实测、人工确认点和授权。提交时只放声明的 JSON、ZIP 与目录项。请勿提交用户文件、真实样本、输出成品、脚本和宏。
5. 更新已收录模板时提高目录版本、更新当前包名和摘要，在版本记录中保留旧版。审核人先检查 JSON 和包摘要，再在隔离的纸舟副本中重复运行示例。新增工具或参数必须先更新可信应用与校验规则。

## 许可

本库自有工作流、代码和样例使用 [Apache-2.0](LICENSE)。请勿贡献来源不明的业务数据或模板。

## 维护与验证

[目录清单](catalog.json) 给出每个 ZIP 的 SHA-256。完整性校验无法代替来源核查和结果复核。独立校验器检查 [JSON Schema](workflow.schema.json)、版本、端口、步骤连接、文件路径、未压缩 ZIP、校验和与布局一致性。它不执行模板，也不能证明排版或业务逻辑正确。

把本目录作为新仓库根目录时，保留隐藏的 `.github` 文件夹。PR 检查从目标分支读取校验器，再把候选内容作为数据检查。保持只读权限，保护校验器和工作流配置，合并前由维护者使用可信版本的桌面解析器再次检查。此目录未绑定远程地址，应用也不会在后台请求 GitHub。
