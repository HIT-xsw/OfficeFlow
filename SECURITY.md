# 安全反馈

OfficeFlow 1.0.0-rc.1 处于发布前验证阶段，尚未建立长期维护版本或响应时限承诺。

## 私下报告

若官方仓库已开通 GitHub 私密漏洞报告，可从仓库的 Security 页面选择 Report a vulnerability。参见 [GitHub 的私密报告说明](https://docs.github.com/en/code-security/security-advisories/guidance-on-reporting-and-writing-information-about-vulnerabilities/privately-reporting-a-security-vulnerability)。若入口未开通，请使用与项目维护者已有的受信任私下渠道，或仅公开询问可用的私下渠道。请勿公开上传可利用的样本、个人资料、运行数据库、密钥或完整路径。

报告请写明版本、发行形式、系统、涉及的组件和受影响的数据范围。仅使用可安全分享的虚构数据提供最小复现。隐私注意事项见 [隐私说明](PRIVACY.md)。

## 本地防护与维护检查

- 处理来源不明的文档前先在隔离环境中检查副本。请勿启用宏、自动执行外部链接，或用管理员身份绕过文件权限。
- 从已确认的分发来源取得软件和组件。SHA-256 用于比对文件内容，签名、发布者身份和下载渠道需另外核对。
- 更新依赖后核查锁文件、二进制和许可证。复测文档解析上限、外部关系、压缩路径、模板导入、输出冲突、恢复和撤销。扫描日志与示例，确认没有个人资料。
- 在仓库开放前，由维护者核实私密报告入口或另行公布可验证的联系方式。修复经复测后再协调披露范围和时间。
