using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ObsPluginManager
{
    public sealed class ScanOptions
    {
        public string InstallPath { get; set; }
        public string ProgramDataPlugins { get; set; }
        public string ConfigPath { get; set; }
        public bool Portable { get; set; }
        public static ScanOptions ForInstall(string path, bool portable)
        {
            return new ScanOptions {
                InstallPath = Paths.Full(path), Portable = portable,
                ProgramDataPlugins = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "obs-studio", "plugins"),
                ConfigPath = portable ? Path.Combine(path, "config", "obs-studio", "plugin_config") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "obs-studio", "plugin_config")
            };
        }
    }
    public sealed class Plugin
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Version { get; set; }
        public string ModulePath { get; set; }
        public List<string> ModulePaths { get; set; }
        public string BundlePath { get; set; }
        public string Layout { get; set; }
        public string DataPath { get; set; }
        public string ConfigPath { get; set; }
        public bool IsProtected { get; set; }
        public string BlockReason { get; set; }
        public string Note { get; set; }
        public string Kind { get { return Texts.Translate(IsProtected ? "内置 · 受保护" : "第三方插件"); } }
        public string State { get { return Texts.Translate(IsProtected ? "受保护" : !String.IsNullOrEmpty(BlockReason) ? "需要检查" : "可预览卸载"); } }
        public string LayoutText { get { return Texts.Translate(Layout); } }
        public string NoteText { get { return Texts.Translate(Note); } }
        public string VersionText { get { return Texts.Translate(Version); } }
        public string Location { get { return Path.GetDirectoryName(ModulePath); } }
        public string Key { get { return ModulePath; } }
    }
    public sealed class ScanResult
    {
        public List<Plugin> Plugins = new List<Plugin>();
        public List<string> Warnings = new List<string>();
        public List<string> Dependencies = new List<string>();
    }
    public sealed class FileEntry
    {
        public string Path { get; set; }
        public string Hash { get; set; }
        public long Size { get; set; }
        public string Role { get; set; }
        public string BackupName { get; set; }
        public string SizeText { get { return Sizes.Format(Size); } }
        public string RoleText { get { return Texts.Translate(Role); } }
    }
    public sealed class RemovalPlan
    {
        public Plugin Plugin { get; set; }
        public bool IncludeConfig { get; set; }
        public List<FileEntry> Files { get; set; }
        public ObsRecordChange ManagerRecord { get; set; }
        public int ManagerRecordCount { get { return ManagerRecord == null ? 0 : ManagerRecord.Count; } }
        public long Bytes { get { return Files.Sum(f => f.Size); } }
    }
    public sealed class Journal
    {
        public int Format { get; set; }
        public string Id { get; set; }
        public string Created { get; set; }
        public string PluginId { get; set; }
        public string ModulePath { get; set; }
        public string InstallPath { get; set; }
        public bool Portable { get; set; }
        public bool IncludeConfig { get; set; }
        public string Layout { get; set; }
        public string Status { get; set; }
        public List<FileEntry> Files { get; set; }
        public ObsRecordChange ManagerRecord { get; set; }
        public bool CanDelete { get { return Status == "已卸载" || Status == "已恢复" || Status == "失败，已回滚"; } }
        public string Display { get { return Created + "   " + PluginId + "   [" + Texts.Translate(Status) + "]"; } }
    }
    public static class Sizes
    {
        public static string Format(long size) { return size >= 1048576 ? (size / 1048576.0).ToString("0.0") + " MB" : (size / 1024.0).ToString("0.0") + " KB"; }
    }
}
