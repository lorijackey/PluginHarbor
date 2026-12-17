using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace ObsPluginManager
{
    public static class Texts
    {
        public static bool IsEnglish { get; set; }
        private static string settingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ObsPluginManager", "settings.json");
        public static string SettingsPath { get { return settingsPath; } set { settingsPath = value; } }
        public static string T(string chinese, string english) { return IsEnglish ? english : chinese; }
        public static void Load(string path = null)
        {
            IsEnglish = !CultureInfo.CurrentUICulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
            string file = path ?? SettingsPath;
            try {
                Paths.NoLinks(file);
                if (!File.Exists(file)) return;
                var data = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(file));
                object language;
                if (data != null && data.TryGetValue("language", out language)) {
                    if (String.Equals(language as string, "en", StringComparison.OrdinalIgnoreCase)) IsEnglish = true;
                    else if (String.Equals(language as string, "zh-CN", StringComparison.OrdinalIgnoreCase)) IsEnglish = false;
                }
            } catch (IOException) { } catch (UnauthorizedAccessException) { } catch (ArgumentException) { } catch (InvalidOperationException) { }
        }
        public static void Save(bool english, string path = null)
        {
            string file = Paths.Full(path ?? SettingsPath), temporary = file + ".tmp";
            Paths.NoLinks(file); Paths.NoLinks(temporary);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(temporary, new JavaScriptSerializer().Serialize(new { language = english ? "en" : "zh-CN" }), new UTF8Encoding(false));
            if (File.Exists(file)) File.Replace(temporary, file, null); else File.Move(temporary, file);
            IsEnglish = english;
        }
        private static readonly Dictionary<string, string> English = new Dictionary<string, string>(StringComparer.Ordinal) {
            { "OBS 插件管理器", "OBS Plugin Manager" },
            { "▦   插件库", "▦   Plugin library" }, { "↶   备份与恢复", "↶   Backups" },
            { "本地管理 · 可恢复卸载", "Local management · Restorable" },
            { "让每个插件，都有迹可循。", "Know every plugin." },
            { "查看安装来源、核对关联文件，按需卸载与恢复。", "Inspect installed files. Uninstall and restore with confidence." },
            { "↻  重新扫描", "↻  Scan again" }, { "OBS 安装目录", "OBS installation folder" },
            { "选择包含 bin、data 等文件夹的 OBS 根目录", "Select the OBS root folder containing bin and data" },
            { "浏览…", "Browse…" }, { "便携模式", "Portable mode" },
            { "扫描安装目录下的 plugins，配置位于 config/obs-studio", "Scan plugins in the installation folder; settings are in config/obs-studio" },
            { "第三方插件", "Third-party plugins" }, { "受保护的内置模块", "Protected built-in modules" },
            { "OBS 进程状态", "OBS process" }, { "检测中", "Checking" }, { "运行中", "Running" }, { "已退出", "Not running" },
            { "按插件名称、版本或路径搜索", "Search by plugin name, version or path" }, { "搜索插件", "Search plugins" },
            { "搜索插件名称、版本或安装路径…", "Search plugins, versions or installation paths…" },
            { "显示内置模块", "Show built-in modules" }, { "插件 / 模块", "Plugin / module" },
            { "版本", "Version" }, { "状态", "Status" }, { "正在扫描本机插件…", "Scanning installed plugins…" },
            { "插件详情", "PLUGIN DETAILS" }, { "选择一个插件", "Select a plugin" }, { "安装位置", "INSTALLATION PATH" },
            { "选择左侧插件，查看关联文件与卸载范围。", "Select a plugin to inspect its files and uninstall scope." },
            { "同时清理插件配置", "Also remove plugin settings" },
            { "默认保留配置；卸载前会校验备份。", "Settings kept by default. Backups are verified." },
            { "查看卸载清单 →", "Preview uninstall →" }, { "就绪", "Ready" },
            { "内置 · 受保护", "Built-in · Protected" }, { "受保护", "Protected" }, { "需要检查", "Needs review" },
            { "可预览卸载", "Ready to review" }, { "未提供版本", "Not specified" },
            { "OBS 内置", "OBS built-in" }, { "便携目录", "Portable folder" }, { "新布局", "New layout" },
            { "旧布局", "Legacy layout" }, { "旧式 ", "Legacy " },
            { "OBS 内置模块，仅供查看。", "Built-in OBS module. Read-only." },
            { "旧式安装：包含模块、同名调试文件和专属资源目录。共享依赖、安装器记录及非标准位置残留需人工核对。", "Legacy installation: includes modules, matching debug symbols and dedicated resources. Shared dependencies, installer records and nonstandard files require manual review." },
            { "独立目录：包含目录内的模块、依赖及资源。安装器注册信息和目录外文件需另行核对。", "Dedicated folder: includes its modules, dependencies and resources. Installer registrations and files outside this folder require separate review." },
            { " 检测到同名插件的多处安装；每处单独管理，共用配置暂不可清理。", " Multiple installations share this name. They are managed separately; shared settings cannot be removed yet." },
            { "插件目录", "Plugin folder" }, { "插件模块", "Plugin module" }, { "调试符号", "Debug symbols" }, { "插件资源", "Plugin resources" }, { "插件配置", "Plugin settings" },
            { "已备份，等待卸载", "Backed up, pending uninstall" }, { "卸载中，可恢复", "Uninstalling, recoverable" },
            { "失败，已回滚", "Failed, rolled back" }, { "需要恢复", "Recovery required" }, { "已卸载", "Uninstalled" }, { "已恢复", "Restored" }, { "备份中", "Backing up" },
            { "请选择本地磁盘上的绝对路径。", "Select an absolute path on a local drive." },
            { "不处理符号链接或目录联接：", "Symbolic links and directory junctions are not supported: " },
            { "OBS 安装目录不存在。", "The OBS installation folder does not exist." },
            { "检测到 OBS_PLUGINS_PATH 自定义目录，首版未扫描该路径。", "A custom OBS_PLUGINS_PATH is set. This version does not scan that path." },
            { "目录缺少可识别的同名 OBS 模块：", "No matching OBS module was recognized in: " },
            { "该目录包含多个不同插件，无法安全确定独立卸载范围。", "This folder contains multiple plugins; an independent uninstall scope cannot be determined safely." },
            { "插件已变化，请重新扫描。", "The plugin has changed. Scan again." },
            { "不能卸载 OBS 内置模块。", "Built-in OBS modules cannot be uninstalled." },
            { "多处安装共用配置，请先取消“同时清理插件配置”。", "Multiple installations share these settings. Clear “Also remove plugin settings” first." },
            { "备份位置与卸载目录重叠。", "The backup location overlaps the uninstall folder." },
            { "备份位置与插件文件重叠。", "The backup location overlaps plugin files." },
            { "备份不能放在待卸载目录内。", "Backups cannot be stored inside a folder being uninstalled." },
            { "没有可卸载文件。", "There are no files to uninstall." },
            { "另一项插件操作正在进行。", "Another plugin operation is in progress." },
            { "文件在预览后发生变化，请重新预览。", "Files have changed since the preview. Generate a new preview." },
            { "文件已变化：", "File changed: " }, { "备份校验失败：", "Backup verification failed: " },
            { "文件已被替换：", "File replaced: " },
            { "卸载未完成，部分文件需要从备份恢复：", "Uninstall did not complete. Some files must be restored from: " },
            { "卸载未完成", "Uninstall did not complete" }, { "，已回滚。", ". Removed files were restored." },
            { "，原文件未删除。", ". Original files were not deleted." },
            { "请先退出 OBS，再卸载或恢复插件。", "Exit OBS before uninstalling or restoring plugins." },
            { "无效的备份编号。", "Invalid backup ID." },
            { "找不到当前 OBS 安装对应的备份。", "No matching backup was found for this OBS installation." },
            { "无效的备份清单。", "Invalid backup manifest." },
            { "备份清单包含越界路径。", "The backup manifest contains an out-of-scope path." },
            { "备份文件校验失败：", "Backup file verification failed: " },
            { "原位置已存在不同内容，恢复已停止：", "Restore stopped because different content already exists at: " },
            { "恢复目标已变化。", "The restore destination has changed." },
            { "恢复文件校验失败：", "Restored file verification failed: " },
            { "备份模块路径不属于当前 OBS 安装。", "The backed-up module path does not belong to this OBS installation." },
            { "该备份仍可能用于恢复未完成的操作，暂不能删除。", "This backup may still be needed to recover an unfinished operation and cannot be deleted yet." },
            { "目录或模式已改变，请重新扫描。", "The folder or mode changed. Scan again." },
            { "此位置可能需要管理员权限。可关闭程序后右键“以管理员身份运行”，再重新扫描和预览。", "This location may require administrator permissions. Close the app, choose Run as administrator, then scan and preview again." },
            { "操作未完成", "Operation incomplete" }, { "正在读取模块信息…", "Reading module information…" },
            { "请选择 OBS 根目录，目录中应包含 bin/64bit/obs64.exe。", "Select the OBS root folder containing bin/64bit/obs64.exe." },
            { "扫描未完成", "Scan incomplete" },
            { "未发现第三方插件，可显示内置模块或更换目录。", "No third-party plugins found. Show built-in modules or choose another folder." },
            { "没有匹配的插件", "No matching plugins" }, { "请先扫描当前 OBS 目录。", "Scan the current OBS folder first." },
            { "正在计算文件清单并校验内容…", "Preparing the file list and verifying contents…" },
            { "无法生成卸载清单", "Could not create the uninstall preview" },
            { "卸载清单已生成，等待核对。", "Uninstall preview ready for review." },
            { "卸载预览 · ", "Uninstall preview · " }, { "核对卸载文件", "Review files to uninstall" },
            { " 个文件 · ", " files · " }, { "包含插件配置", "Include plugin settings" }, { "保留插件配置", "Keep plugin settings" },
            { "文件路径", "File path" }, { "归属", "Type" }, { "大小", "Size" },
            { "完整备份将保存在：", "Complete backup location: " }, { "取消", "Cancel" },
            { "备份并卸载", "Back up and uninstall" }, { "正在备份并卸载…", "Backing up and uninstalling…" },
            { "插件已卸载，备份：", "Plugin uninstalled. Backup: " }, { "卸载完成", "Uninstall complete" },
            { "备份与恢复", "Backups and restore" }, { "正在校验并恢复备份…", "Verifying and restoring backup…" },
            { "插件已恢复", "Plugin restored" }, { "恢复未完成", "Restore incomplete" },
            { "恢复中，可重试", "Restoring, retry available" },
            { "恢复未完成，备份已保留，可重试恢复。", "Restore did not complete. The backup has been kept; you can retry." },
            { "无法确定 OBS 插件管理器配置目录。", "Could not determine the OBS Plugin Manager settings folder." },
            { "OBS 插件管理器配置位置有重复定义，已停止清理记录。", "Duplicate OBS Plugin Manager configuration locations were found. Record cleanup stopped." },
            { "无效的 OBS 插件记录名称。", "Invalid OBS plugin record name." },
            { "备份中的 OBS 插件记录路径或插件名称不匹配。", "The backed-up OBS plugin record path or plugin name does not match." },
            { "OBS 插件管理器记录在预览后已变化，请重新预览。", "OBS Plugin Manager records changed after the preview. Generate a new preview." },
            { "待清理的 OBS 插件记录与预览不符。", "The OBS plugin records to remove do not match the preview." },
            { "OBS 插件记录清理内容校验失败。", "OBS plugin record cleanup verification failed." },
            { "OBS 中已有不同的同名插件记录，恢复已停止以避免覆盖：", "OBS already has a different record for this plugin. Restore stopped to avoid overwriting: " },
            { "无效的 OBS 插件记录备份。", "Invalid OBS plugin record backup." },
            { "备份包含其他插件的 OBS 管理记录。", "The backup contains OBS records belonging to other plugins." },
            { "OBS 插件管理器记录路径不是文件。", "The OBS Plugin Manager record path is not a file." },
            { "OBS 插件记录文件过大，已停止自动处理。", "The OBS plugin record file is too large for automatic processing." },
            { "OBS 插件配置不是有效的 UTF-8 文件。", "The OBS plugin configuration is not valid UTF-8." },
            { "OBS 插件管理器记录为空或格式未知，已停止自动处理。", "OBS Plugin Manager records are empty or use an unknown format. Automatic processing stopped." },
            { "OBS 插件管理器记录不是有效的 JSON。", "OBS Plugin Manager records are not valid JSON." },
            { "OBS 插件管理器记录结构未知，已停止自动处理。", "OBS Plugin Manager records use an unknown structure. Automatic processing stopped." },
            { "OBS 插件管理器包含无效的插件记录。", "OBS Plugin Manager contains an invalid plugin record." },
            { "OBS 插件管理器记录字段缺失或类型未知：", "An OBS Plugin Manager record field is missing or has an unknown type: " },
            { "OBS 插件管理器记录包含无效名称或启用状态。", "OBS Plugin Manager records contain an invalid name or enabled state." },
            { "OBS 插件管理器记录必须是 JSON 数组。", "OBS Plugin Manager records must be a JSON array." },
            { "OBS 插件管理器记录含重复字段，已停止自动处理。", "OBS Plugin Manager records contain duplicate fields. Automatic processing stopped." },
            { "OBS 插件管理器记录已变化，操作已停止。", "OBS Plugin Manager records changed. The operation stopped." },
            { "OBS 插件管理器记录已被替换，操作已停止。", "OBS Plugin Manager records were replaced. The operation stopped." }
        };
        private static readonly KeyValuePair<string, string>[] Fragments = English.OrderByDescending(p => p.Key.Length).ToArray();
        public static string Translate(string value)
        {
            if (!IsEnglish || String.IsNullOrEmpty(value)) return value;
            string exact;
            if (English.TryGetValue(value, out exact)) return exact;
            foreach (var pair in Fragments) value = value.Replace(pair.Key, pair.Value);
            return value;
        }
    }
}
