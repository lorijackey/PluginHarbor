# Contributing

Please describe the problem first. Include the OBS version, Windows version, plugin layout and a minimal reproduction. Redact usernames and full paths. Do not attach settings, backup directories, stream keys or private logs.

For a change, fork the repository, create a branch and run `./build.ps1 -Test` from the repository root on Windows. Use isolated fixtures for file operations. Include regression coverage for changes to file ownership, restore or record handling. Check the English and Simplified Chinese UI when changing user-facing text.

In your pull request, explain the user-visible change, test evidence and known limits. Disclose significant AI assistance. Keep generated output and personal data out of the commit.

## 参与开发

请提供最小复现步骤、系统和软件版本、插件安装布局，以及脱敏后的报错。请勿上传真实配置、备份、推流密钥或私人日志。文件操作只用隔离样本测试。提交前在 Windows 仓库根目录运行 `./build.ps1 -Test`，涉及界面时检查中英文显示。请在拉取请求中说明改动、验证结果、已知限制及 AI 使用情况。
