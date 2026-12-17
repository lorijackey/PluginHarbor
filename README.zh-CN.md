# PluginHarbor · 插件卸载与备份工具

**PluginHarbor 是一款独立运行的 Windows 桌面软件，专门管理 OBS Studio 的第三方插件。** 你可以查看已安装的插件、版本和安装位置，卸载前还能逐项核对将要移除的文件和 OBS 管理记录。

卸载前，软件会自动创建并校验本地备份。插件设置默认保留，想重新使用插件时，可以在“备份与恢复”中还原。界面支持简体中文和英文。

[English](README.md) · [更新记录](CHANGELOG.md) · [参与开发](CONTRIBUTING.md) · [安全问题](SECURITY.md) · [MIT 许可证](LICENSE)

**v0.2.0-beta.1 公开测试版**，面向 Windows 10/11 x64。运行包未进行代码签名。首次试用前，请单独备份重要配置。

![以虚构插件数据展示的中文界面](docs/preview-zh-CN.png)

图中为示例插件。下载包不含 OBS Studio 或第三方插件。项目由维护者提出需求并试用早期版本，主要代码、界面、测试和文档由 OpenAI Codex 生成。

## 运行与开发

项目使用 C#、WPF 和 .NET Framework 4.8，无第三方运行时依赖。

从 GitHub Releases 下载 `PluginHarbor-0.2.0-beta.1-win-x64.zip`，完整解压后双击 `PluginHarbor.exe`。从源码构建时，程序位于 `bin` 目录。普通扫描无需管理员权限。卸载 Program Files 等受保护目录中的插件若提示权限不足，关闭程序，右键以管理员身份运行，然后重新扫描、预览。

```powershell
# 在项目根目录运行；使用 Windows 自带的 .NET Framework C# 编译器
.\build.ps1

# 编译并运行隔离文件系统测试
.\build.ps1 -Test

# 在 dist 目录生成源码包、运行包及 SHA-256 校验文件
.\package.ps1
```

构建脚本不联网、不安装 SDK 或 NuGet 包。需要 Windows 10/11 x64 与 .NET Framework 4.8 或更新的 4.x 运行时。也提供 `PluginHarbor.csproj`，供安装了 .NET Framework 4.8 开发工具的 Visual Studio 使用。

## 使用流程

1. 选择 OBS 安装根目录，例如 `C:\Program Files\obs-studio`。自定义安装路径可通过“浏览”指定。便携安装勾选“便携模式”，程序也会识别根目录的 `portable_mode.txt` / `portable_mode` 标记。
2. 扫描后查看插件名称、文件版本和安装路径。内置模块默认隐藏，可勾选显示；依赖 DLL 不作为独立插件列出。
3. 选中第三方插件，按需勾选“同时清理插件配置”。默认保留配置。
4. 点击“查看卸载清单”，核对每个文件、大小和归属。退出 OBS 后确认“备份并卸载”。
5. 需要撤销时进入“备份与恢复”，选中当前 OBS 安装对应的备份并恢复。目标路径有不同文件时不会覆盖。

界面语言可切换为简体中文或 English，并记住选择。设置保存在 `%LOCALAPPDATA%\ObsPluginManager\settings.json`。名称、路径等插件自身提供的内容不会翻译；系统文件选择器和消息框按钮仍由 Windows 系统语言决定。

备份位于 `%LOCALAPPDATA%\ObsPluginManager\Backups`，包含逐文件副本和 `manifest.json`。在“备份与恢复”中可打开备份根目录、打开选中备份的文件夹或永久删除选中的备份。删除备份只移除恢复副本，不卸载或改动当前已安装的插件；删除后无法再使用这份备份恢复。确认不再需要恢复时，也可以在文件资源管理器中删除对应的整个备份子目录。

程序不会自动清除备份，卸载也不会立即释放备份占用的空间。进行中、需要恢复或状态未知的备份禁止从界面清理，应先完成恢复。备份的配置文件可能包含插件凭据，应按原配置同等保管。备份列表只显示当前 OBS 安装对应的可识别记录；打开根目录可查看全部文件夹。

## OBS 插件管理器记录

OBS 33 在 `obs-studio/plugin_manager/modules.json` 中记住已发现插件。v0.2 卸载最后一份同名插件时，自动按 `module_name` 精确移除对应记录，避免 OBS 下次启动后再显示“以前安装过，现在找不到了”。这项清理独立于“同时清理插件配置”选项，预览会显示即将清理的记录数量。

记录位置默认是 `%APPDATA%\obs-studio\plugin_manager\modules.json`，便携版使用 `OBS\config\obs-studio\plugin_manager\modules.json`；同时遵循 OBS 的自定义插件管理设置位置。其他插件的记录与启用状态保留不变；如果还有同名插件安装，则保留共用记录。

移除的记录会保存到卸载备份中。恢复时将记录合并回当前配置，保留其他插件后来发生的变动；同名记录已被修改时停止恢复，不直接覆盖整个 `modules.json`。JSON 损坏或结构不受支持时拒绝清理并停止卸载。旧版本备份仍支持文件恢复，但不包含当时未保存的 OBS 管理记录。

这项功能在新卸载时执行，不会批量删除以前已经遗留的所有缺失记录。旧版操作留下的提示仍可在 OBS 内用“删除”清理。

## 扫描与卸载范围

| 安装布局 | 识别位置 | 卸载范围 |
| --- | --- | --- |
| OBS 33 新布局 | `%ProgramData%\obs-studio\plugins\名称\名称.dll` | 该独立插件目录的所有文件 |
| ProgramData 旧布局 | `名称\bin\64bit\名称.dll`，兼容 32bit | 该独立插件目录的所有文件 |
| Program Files 旧布局 | `OBS\obs-plugins\64bit\名称.dll` / `32bit` | 两种架构的同名模块、PDB，以及 `data\obs-plugins\名称` |
| 便携模式 | `OBS\plugins\名称\…` 与旧式 `obs-plugins` | 按对应布局处理，不扫描系统 ProgramData |
| OBS 33 内置模块 | `OBS\core\名称\…` | 只读保护 |
| 插件配置（可选） | `%APPDATA%\obs-studio\plugin_config\名称`；便携版为 `OBS\config\obs-studio\plugin_config\名称` | 仅完全同名的专属目录 |

旧式 32 位、64 位模块作为同一个插件安装管理，避免只移除一份却删除共用资源。不同目录存在同名插件时分别列出，并禁止清理它们可能共用的配置。

通过 PE 导出表检查 `obs_module_load`、`obs_module_set_pointer`、`obs_module_ver`，不会加载或运行插件 DLL。扫描代表“磁盘上存在可识别模块”，不代表 OBS 当前已加载、启用或兼容它。缺少版本资源时显示“未提供版本”。

## 卸载边界

当前实现的是**归属明确文件和 OBS 管理记录的可恢复卸载**，不承诺任意第三方插件都零残留：

- 旧式布局中的共享依赖 DLL、外部运行库和无法确定归属的文件会保留。例如 Spectralizer 的 `libfftw3-3.dll` 不会仅凭位置被删除。
- 不修改 Windows 安装器数据库、卸载注册表、驱动、服务，也不运行第三方卸载器。通过 EXE/MSI 安装的插件可能仍会出现在 Windows 应用列表中。
- 配置仅匹配标准 `plugin_config/插件名`，不清理 OBS 场景集合、全局设置、插件嵌入场景的数据或插件自定义目录。
- 不扫描环境变量指定的自定义插件目录；检测到 `OBS_PLUGINS_PATH` 时会提示。Lua/Python 脚本、VST 插件暂不支持。
- 一个目录包含多个不同 OBS 模块、目录联接/符号链接，或权限不足时，会停止相关卸载而不是推测文件归属。
- OBS 32 及更早版本使用内置模块名称保护表，OBS 33 另按 `core` 目录保护；未来新内置模块和布局需要继续维护。

下一阶段可增加插件专属清理规则、安装器记录匹配及依赖关系分析，逐步扩大“干净卸载”的可证明范围。

## 文件操作保护

预览时计算 SHA-256；确认后重新扫描并比较文件集合与内容，变化则要求重新预览。备份全部文件并逐一校验后才开始删除，操作日志采用临时文件与原子替换保存。普通异常尝试恢复已删文件，恢复失败则保留备份并报告位置。进程崩溃或断电后可从备份记录恢复；这不等同于文件系统原子事务。

卸载和恢复检查 OBS 进程，并用命名互斥锁防止管理器间并发操作。拒绝目录联接、符号链接、路径越界和恢复覆盖。备份恢复验证文件哈希与当前 OBS 安装路径。恢复原文件内容，不保证复原原 ACL、备用数据流和所有文件系统元数据。请勿在操作中启动 OBS、升级插件或同时操作插件目录。

## 验证

自动测试使用项目 `artifacts/tests/` 下的隔离样本；不卸载真实 OBS 插件。涵盖 PE 识别、新旧布局、内置保护、双架构合并、共享配置、备份恢复、失败回滚、预览过期、文件锁、备份损坏、清单越界、恢复冲突及目录联接。

v0.2 的 37 项隔离测试已通过，增加了 OBS 记录精确清理、合并恢复、自定义路径、备份删除边界、并发互斥、恢复失败重试和语言偏好持久化验证。中英文主界面、记录清理预览、旧备份列表及打开备份文件夹入口已进行桌面检查。目录联接测试需要允许运行环境创建测试目录联接；受限沙箱可能拒绝该步骤。

开发时使用 OBS 33.0.3 验证了只读扫描和界面预览。自动化卸载与恢复使用隔离样本，尚未覆盖所有插件、OBS 版本及 Windows 版本组合。

## 代码结构

- `src/PeImage.cs`：只读 PE 模块识别。
- `src/Engine.cs`：安装发现、扫描、路径检查、卸载计划、备份、回滚、恢复。
- `src/Models.cs`：扫描结果、插件、清单和备份日志。
- `src/ObsRecords.cs`：OBS 插件管理记录定位、精确移除与合并恢复。
- `src/Texts.cs`：中文/英文文案与语言偏好。
- `src/MainWindow.xaml` / `src/App.cs`：双语 WPF 界面与交互。
- `tests/EngineTests.cs`：无测试框架依赖的文件系统集成测试。

## 布局依据

- [OBS 官方插件指南](https://obsproject.com/kb/plugins-guide)
- [OBS 33 新旧目录及便携布局说明](https://obsproject.com/kb/legacy-plugin-developer-info)
- [OBS 模块加载源码](https://github.com/obsproject/obs-studio/blob/master/libobs/obs-module.c)
- [OBS 33.0.3 插件管理记录读写](https://github.com/obsproject/obs-studio/blob/33.0.3/frontend/plugin-manager/PluginManager.cpp)
- [OBS 33.0.3 全局与便携配置路径](https://github.com/obsproject/obs-studio/blob/33.0.3/frontend/OBSApp.cpp)

本项目为独立工具，与 OBS Project 无隶属关系。
