# G / H 边界验收

**三处修复已在隔离目录复测通过。** 包括空 OCR 文件误报可用、第二步建目录失败未记入历史、文件占用缺少中文提示。磁盘实际写满、目录权限限制和全新系统部署仍需实机验证。

本次使用 Windows x64 和 1.0.0-rc.1 的本地构建。确认引擎 DLL 更新时间晚于 Program.cs 后，将 bin/engine、desktop、测试和依赖复制到新的独立目录，核对文件摘要并使用虚构数据运行。未修改系统权限、安装程序或对外请求。下面的摘要用于区分本次复测和较早的打包检查。本文保留这些分阶段检查。随后已在最终 Lite 和 Full 两个实包内重跑 boundary.ps1 和 release-engine.ps1，均通过。最终打包状态见[候选版验收记录](verification.md)。

| 复测文件 | SHA-256 前 16 位 |
|---|---|
| OfficeFlow.Engine.dll | 86E691E50E9F5041 |
| desktop/runner.cjs | 8167CEC56099AFF7 |
| desktop/components.cjs | F9D81D99B8C955BC |
| tests/boundary.ps1 | 5F5055139C44884E |

## 已执行

| 逐项检查 | 观察结果 |
|---|---|
| 源件只读、目标独占锁 | 只读 TXT 可生成副本。第二个同名目标被另一进程独占锁定时，第一份已写入，失败任务计新增 1。第二项标记待核，未给出成功文件。 |
| 文件冲突和换目录 | 释放锁后把冲突文件设为只读。重跑复用 1 份、待核 1 份，未覆盖原目标。换新目录得到 2 份。输入摘要不变。 |
| 手改与复用保护 | 两项中手改一项，重启引擎后预览只列另一项可撤。撤销后手改内容未变，未改文件移入 .officeflow-undo。后续任务复用过的文件也受保护。 |
| 模板间的补填隔离 | 名单不变，甲班模板补齐地点后生成 1 份。切换乙班模板仍传入旧补填，生成 0 份并要求重填。进度事件未携带补填值或试验目录。清除批次后无法再读取配置，已生成文件仍在。 |
| 修订与模板导出 | 合成 DOCX 含插入修订时，生成通知被阻止，模板摘要不变。另用仓库源码的工作流导出器核查 ZIP 的三个条目，运行时手填列名、值和批次信息不进入包，重新打开需要补填。未覆盖每种 Word 隐私元数据。 |
| 跨步骤记录 | 先重命名再打包。第二步目录与已有文件重名时保留原文件，历史中同时出现第 1/2 步 rename 完成和第 2/2 步 zip 失败。恢复第一步的参数快照，换目录后两步均完成。 |
| 组件状态 | 三个同名空文件未被当作可用的 OCR 组件，ready 为 false。校验函数拒绝摘要不符的合成内容。只读取状态和校验文件，未加载或执行合成组件。 |
| 中文处理建议 | 单独取出 src/App.tsx 的 explain 和 errorText 函数，输入实际锁定错误和五条模拟错误。文件占用、空间不足、目录拒写和同名冲突均给出中文建议并保留系统原文。此项是函数测试，未操作最终包窗口。 |

## 较早构建的发行物检查

修复前曾检查两版便携目录，引擎 DLL 摘要前缀为 0C4257D3F26CCBB7。两个 ZIP 和两个 Setup 文件的 SHA-256 与同目录清单一致，许可候选、专项公告和隐私、安全、第三方说明与当时源码匹配。轻量版无随包组件。完整版的 LibreOffice MSI、OCR 核心与中英文模型共四个文件均通过组件摘要核对。未启动安装器。以上结果仅适用于该轮构建。

## 仍需处理或复验

- **磁盘不足与只读目录。** 脚本在第二步的引擎调用回调中分别传入 ENOSPC、EROFS。执行器终止并向上层报错，保留已完成的第一步，改选目录后两步均由真实引擎完成。这里只验证错误传播和恢复路径。真实文件的只读属性不能代替目录 ACL，回调也未触及磁盘写满时的 SQLite 提交与恢复。需在独立的受限测试卷和只读共享目录上复测这些系统行为。
- **正式部署。** 本轮未涵盖管理员策略、全新用户环境、真实断网、升级回退、首次展开组件或安装与卸载。应独立记录这些环境，不据此宣布全部发行物通过。

## 复现

从仓库根目录使用 PowerShell 7.3 或以上与 Node.js 24。需要本地前端依赖、受支持的中文字体和构建产物。第一条命令用于本地构建，循环部分用于存放在 artifacts/rc 下的两个候选包，其他构建目录请调整路径。脚本为每次运行新建目录，打印完整位置并写入 results.json 和 observations.json。测试目录含本机路径，分享前请脱敏。

~~~powershell
pwsh -NoProfile -File tests/boundary.ps1 -Engine bin/engine/OfficeFlow.Engine.exe
if ($LASTEXITCODE) { throw '本地构建边界测试失败' }
foreach ($edition in 'lite','full') {
    $engine = "artifacts/rc/$edition/OfficeFlow-win-x64/resources/app/bin/engine/OfficeFlow.Engine.exe"
    pwsh -NoProfile -File tests/boundary.ps1 -Engine $engine
    if ($LASTEXITCODE) { throw "边界测试失败 $edition" }
}
~~~

-Scratch 可指定可写的测试根目录。-SkipNotice 跳过中文通知和 DOCX 修订用例，-SkipWorkflowExport 跳过依赖本地前端包的共享模板检查，跳过项不计入通过。脚本会断言空 OCR 文件不能进入可用状态，并检查第二步失败记录。共享模板检查始终使用仓库源码。中文提示函数单测与桌面窗口检查需另行执行。

长路径、占用源件、无效目录和改选目录见 [release-engine.ps1](../tests/release-engine.ps1)。写入中断与恢复见 [reliability.cjs](../tests/reliability.cjs)。模板结构、导入校验与手填值隔离见 [workflow-model.mjs](../tests/workflow-model.mjs)。安装器和 ZIP 校验另见 [check-lite.ps1](../.github/check-lite.ps1)。
