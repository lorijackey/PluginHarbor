using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace ObsPluginManager
{
    public static class Paths
    {
        public static string Full(string path)
        {
            if (String.IsNullOrWhiteSpace(path) || path.Length < 3 || !Char.IsLetter(path[0]) || path[1] != ':' || (path[2] != '\\' && path[2] != '/') || path.IndexOf(':', 2) >= 0)
                throw new IOException("请选择本地磁盘上的绝对路径。");
            string full = Path.GetFullPath(path);
            return full.Length > 3 ? full.TrimEnd(Path.DirectorySeparatorChar) : full;
        }
        public static bool Same(string a, string b) { return String.Equals(Full(a), Full(b), StringComparison.OrdinalIgnoreCase); }
        public static bool Within(string path, string root) { return Full(path).StartsWith(Full(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase); }
        public static void NoLinks(string path)
        {
            string current = Full(path);
            while (!String.IsNullOrEmpty(current))
            {
                try { if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new IOException("不处理符号链接或目录联接：" + current); }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
                current = Path.GetDirectoryName(current);
            }
        }
        public static IEnumerable<string> Files(string root)
        {
            NoLinks(root);
            if (!Directory.Exists(root)) yield break;
            foreach (string file in Directory.GetFiles(root)) { NoLinks(file); yield return Full(file); }
            foreach (string directory in Directory.GetDirectories(root))
                foreach (string file in Files(directory)) yield return file;
        }
        public static string Hash(string path)
        {
            using (var stream = File.OpenRead(path)) return Hash(stream);
        }
        public static string Hash(Stream stream)
        {
            stream.Position = 0;
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
        }
        public static bool SafeId(string id)
        {
            return !String.IsNullOrWhiteSpace(id) && id != "." && id != ".." && id == Path.GetFileName(id) && id.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && id == id.TrimEnd(' ', '.');
        }
    }
    public sealed class Scanner
    {
        // Defense for OBS <= 32, where core and third-party modules share a directory.
        private static readonly HashSet<string> Builtins = new HashSet<string>((
            "aja aja-output-ui coreaudio-encoder decklink decklink-captions decklink-output-ui frontend-tools image-source linux-alsa linux-jack linux-pipewire linux-pulseaudio linux-v4l2 linux-capture mac-avcapture mac-capture mac-syphon nv-filters obs-browser obs-ffmpeg obs-filters obs-nvenc obs-outputs obs-qsv11 obs-text obs-transitions obs-vst obs-webrtc obs-websocket obs-x264 rtmp-services text-freetype2 vlc-video win-capture win-dshow win-wasapi").Split(' '), StringComparer.OrdinalIgnoreCase);
        public static bool ProtectedId(string id) { return Builtins.Contains(id); }
        public static string DetectInstall()
        {
            var candidates = new List<string>();
            foreach (string key in new[] { @"SOFTWARE\OBS Studio", @"SOFTWARE\WOW6432Node\OBS Studio" })
                using (var reg = Registry.LocalMachine.OpenSubKey(key))
                    if (reg != null && reg.GetValue(null) is string) candidates.Add((string)reg.GetValue(null));
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "obs-studio"));
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "obs-studio"));
            foreach (var path in candidates) if (File.Exists(Path.Combine(path, "bin", "64bit", "obs64.exe"))) return path;
            return candidates.Last();
        }
        public ScanResult Scan(ScanOptions options)
        {
            var result = new ScanResult();
            Paths.NoLinks(options.InstallPath);
            if (!Directory.Exists(options.InstallPath)) throw new DirectoryNotFoundException("OBS 安装目录不存在。");
            ScanBundles(Path.Combine(options.InstallPath, "core"), "OBS 内置", true, options, result);
            if (options.Portable) ScanBundles(Path.Combine(options.InstallPath, "plugins"), "便携目录", false, options, result);
            else ScanBundles(options.ProgramDataPlugins, "ProgramData", false, options, result);
            foreach (var arch in new[] { "64bit", "32bit" })
            {
                string directory = Path.Combine(options.InstallPath, "obs-plugins", arch);
                Try(result, directory, delegate {
                    Paths.NoLinks(directory);
                    if (!Directory.Exists(directory)) return;
                    foreach (string module in Directory.GetFiles(directory, "*.dll"))
                    {
                        Try(result, module, delegate {
                            Paths.NoLinks(module);
                            if (!PeImage.IsObsModule(module)) { result.Dependencies.Add(module); return; }
                            string id = Path.GetFileNameWithoutExtension(module);
                            result.Plugins.Add(Make(id, module, null, "旧式 " + arch, ProtectedId(id), options));
                        });
                    }
                });
            }
            // Legacy x86/x64 copies share one data directory: manage them as one installation.
            foreach (var group in result.Plugins.Where(p => p.BundlePath == null).GroupBy(p => p.Id, StringComparer.OrdinalIgnoreCase).ToList()) {
                if (group.Count() < 2) continue;
                var primary = group.First();
                primary.ModulePaths = group.SelectMany(p => p.ModulePaths).ToList();
                primary.Layout = "旧式 64bit + 32bit";
                foreach (var extra in group.Skip(1).ToList()) result.Plugins.Remove(extra);
            }
            foreach (var group in result.Plugins.Where(p => !p.IsProtected).GroupBy(p => p.Id, StringComparer.OrdinalIgnoreCase))
                if (group.Count() > 1) foreach (var p in group) p.Note += " 检测到同名插件的多处安装；每处单独管理，共用配置暂不可清理。";
            result.Plugins = result.Plugins.OrderBy(p => p.IsProtected).ThenBy(p => p.Id).ToList();
            if (!String.IsNullOrEmpty(Environment.GetEnvironmentVariable("OBS_PLUGINS_PATH")))
                result.Warnings.Add("检测到 OBS_PLUGINS_PATH 自定义目录，首版未扫描该路径。");
            return result;
        }
        private static void Try(ScanResult result, string path, Action action)
        {
            try { action(); } catch (IOException e) { result.Warnings.Add(path + "：" + e.Message); }
            catch (UnauthorizedAccessException e) { result.Warnings.Add(path + "：" + e.Message); }
        }
        private void ScanBundles(string root, string label, bool isCore, ScanOptions options, ScanResult result)
        {
            Try(result, root, delegate {
                Paths.NoLinks(root);
                if (!Directory.Exists(root)) return;
                foreach (var bundle in Directory.GetDirectories(root))
                    Try(result, bundle, delegate {
                        Paths.NoLinks(bundle);
                        string id = Path.GetFileName(bundle);
                        var candidates = new[] { Path.Combine(bundle, id + ".dll"), Path.Combine(bundle, "bin", "64bit", id + ".dll"), Path.Combine(bundle, "bin", "32bit", id + ".dll") };
                        string module = candidates.FirstOrDefault(p => { Paths.NoLinks(p); return File.Exists(p) && PeImage.IsObsModule(p); });
                        if (module == null) { if (!isCore) result.Warnings.Add("目录缺少可识别的同名 OBS 模块：" + bundle); return; }
                        Paths.NoLinks(module);
                        var plugin = Make(id, module, bundle, label + (module == candidates[0] ? " · 新布局" : " · 旧布局"), isCore || ProtectedId(id), options);
                        if (!plugin.IsProtected)
                        {
                            try {
                                var otherModules = Paths.Files(bundle).Where(f => f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && !String.Equals(Path.GetFileNameWithoutExtension(f), id, StringComparison.OrdinalIgnoreCase) && PeImage.IsObsModule(f)).ToList();
                                if (otherModules.Count > 0) plugin.BlockReason = "该目录包含多个不同插件，无法安全确定独立卸载范围。";
                            } catch (IOException e) { plugin.BlockReason = e.Message; }
                            catch (UnauthorizedAccessException e) { plugin.BlockReason = e.Message; }
                        }
                        result.Plugins.Add(plugin);
                    });
            });
        }
        private static Plugin Make(string id, string module, string bundle, string layout, bool builtin, ScanOptions options)
        {
            var version = FileVersionInfo.GetVersionInfo(module);
            return new Plugin {
                Id = id, Name = id, Version = String.IsNullOrWhiteSpace(version.FileVersion) ? "未提供版本" : version.FileVersion,
                ModulePath = Paths.Full(module), ModulePaths = new List<string> { Paths.Full(module) }, BundlePath = bundle, Layout = layout, IsProtected = builtin,
                DataPath = bundle == null ? Path.Combine(options.InstallPath, "data", "obs-plugins", id) : Path.Combine(bundle, "data"),
                ConfigPath = Path.Combine(options.ConfigPath, id),
                Note = builtin ? "OBS 内置模块，仅供查看。" : bundle == null ? "旧式安装：包含模块、同名调试文件和专属资源目录。共享依赖、安装器记录及非标准位置残留需人工核对。" : "独立目录：包含目录内的模块、依赖及资源。安装器注册信息和目录外文件需另行核对。"
            };
        }
    }
    public sealed class PluginService
    {
        private readonly ScanOptions options;
        private readonly string backups;
        private readonly Func<bool> obsRunning;
        internal Action<int> BeforeDelete = null;
        internal Action AfterRecordCleanup = null;
        internal Action AfterRestoreFiles = null;
        public PluginService(ScanOptions options, string backups, Func<bool> obsRunning)
        { this.options = options; this.backups = Paths.Full(backups); this.obsRunning = obsRunning; }
        public string BackupRoot { get { return backups; } }
        public string GetBackupFolder(string id)
        {
            Paths.NoLinks(backups);
            if (id == null) { Directory.CreateDirectory(backups); return backups; }
            if (!Paths.SafeId(id) || !History().Any(j => j.Id == id)) throw new IOException("找不到当前 OBS 安装对应的备份。");
            string folder = Paths.Full(Path.Combine(backups, id));
            if (!Paths.Within(folder, backups) || !Paths.Same(Path.GetDirectoryName(folder), backups)) throw new IOException("无效的备份编号。");
            Paths.NoLinks(folder);
            return folder;
        }
        public void DeleteBackup(string id)
        {
            if (!Paths.SafeId(id)) throw new IOException("无效的备份编号。");
            using (var mutex = new Mutex(false, @"Local\ObsPluginManager.FileOperations")) {
                bool acquired = false;
                try {
                    try { acquired = mutex.WaitOne(0); } catch (AbandonedMutexException) { acquired = true; }
                    if (!acquired) throw new IOException("另一项插件操作正在进行。");
                    string folder = GetBackupFolder(id);
                    var journal = History().Single(j => j.Id == id);
                    if (!journal.CanDelete) throw new IOException("该备份仍可能用于恢复未完成的操作，暂不能删除。");
                    // Enumerate and validate all descendants before changing anything. Never follow junctions.
                    var files = Paths.Files(folder).ToList();
                    foreach (string file in files) if (!Paths.Within(file, folder)) throw new IOException("备份清单包含越界路径。");
                    // Keep the manifest until the end so partial failure leaves an identifiable backup.
                    foreach (string file in files.OrderBy(p => Paths.Same(p, Path.Combine(folder, "manifest.json")) ? 1 : 0)) {
                        Paths.NoLinks(file); File.Delete(file);
                    }
                    PruneDirectory(folder);
                } finally { if (acquired) mutex.ReleaseMutex(); }
            }
        }
        public static bool IsObsRunning()
        {
            foreach (string name in new[] { "obs64", "obs32", "obs" })
                foreach (var process in Process.GetProcessesByName(name)) { process.Dispose(); return true; }
            return false;
        }
        public RemovalPlan Preview(Plugin requested, bool includeConfig)
        {
            var scan = new Scanner().Scan(options);
            Plugin plugin = scan.Plugins.FirstOrDefault(p => Paths.Same(p.ModulePath, requested.ModulePath));
            if (plugin == null) throw new IOException("插件已变化，请重新扫描。");
            if (plugin.IsProtected || Scanner.ProtectedId(plugin.Id)) throw new IOException("不能卸载 OBS 内置模块。");
            if (!String.IsNullOrEmpty(plugin.BlockReason)) throw new IOException(plugin.BlockReason);
            if (includeConfig && scan.Plugins.Count(p => String.Equals(p.Id, plugin.Id, StringComparison.OrdinalIgnoreCase)) > 1)
                throw new IOException("多处安装共用配置，请先取消“同时清理插件配置”。");
            foreach (string root in new[] { plugin.BundlePath ?? plugin.DataPath, includeConfig ? plugin.ConfigPath : null }.Where(p => p != null))
                if (Paths.Within(backups, root) || Paths.Same(backups, root) || Paths.Within(root, backups)) throw new IOException("备份位置与卸载目录重叠。");
            var files = new Dictionary<string, FileEntry>(StringComparer.OrdinalIgnoreCase);
            Action<string, string> add = delegate(string path, string role) {
                Paths.NoLinks(path);
                if (!File.Exists(path)) return;
                if (Paths.Within(backups, path) || Paths.Same(backups, path) || Paths.Within(path, backups)) throw new IOException("备份位置与插件文件重叠。");
                files[Paths.Full(path)] = new FileEntry { Path = Paths.Full(path), Hash = Paths.Hash(path), Size = new FileInfo(path).Length, Role = role };
            };
            if (plugin.BundlePath != null) {
                if (Paths.Within(backups, plugin.BundlePath) || Paths.Same(backups, plugin.BundlePath)) throw new IOException("备份不能放在待卸载目录内。");
                foreach (var file in Paths.Files(plugin.BundlePath)) add(file, "插件目录");
            } else {
                foreach (var module in plugin.ModulePaths) { add(module, "插件模块"); add(Path.ChangeExtension(module, ".pdb"), "调试符号"); }
                foreach (var file in Paths.Files(plugin.DataPath)) add(file, "插件资源");
            }
            if (includeConfig) foreach (var file in Paths.Files(plugin.ConfigPath)) add(file, "插件配置");
            var sorted = files.Values.OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();
            if (sorted.Count == 0) throw new IOException("没有可卸载文件。");
            bool lastInstallation = scan.Plugins.Count(p => String.Equals(p.Id, plugin.Id, StringComparison.OrdinalIgnoreCase)) == 1;
            var record = ObsRecords.Preview(options, plugin.Id, lastInstallation);
            return new RemovalPlan { Plugin = plugin, IncludeConfig = includeConfig, Files = sorted, ManagerRecord = record };
        }
        public string Remove(RemovalPlan approved)
        {
            using (var mutex = new Mutex(false, @"Local\ObsPluginManager.FileOperations"))
            {
                bool acquired = false;
                try {
                    try { acquired = mutex.WaitOne(0); } catch (AbandonedMutexException) { acquired = true; }
                    if (!acquired) throw new IOException("另一项插件操作正在进行。");
                    CheckStopped();
                    var current = Preview(approved.Plugin, approved.IncludeConfig);
                    if (!EqualFiles(approved.Files, current.Files) || !EqualRecord(approved.ManagerRecord, current.ManagerRecord)) throw new IOException("文件在预览后发生变化，请重新预览。");
                    Paths.NoLinks(backups);
                    var held = new List<FileStream>();
                    string folder = null;
                    Journal journal = null;
                    bool deletionStarted = false;
                    try {
                        // Hold read handles that deny writes throughout backup and deletion.
                        foreach (var f in current.Files) {
                            Paths.NoLinks(f.Path);
                            var stream = new FileStream(f.Path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                            held.Add(stream);
                            if (Paths.Hash(stream) != f.Hash) throw new IOException("文件已变化：" + f.Path);
                        }
                        string id = DateTime.UtcNow.ToString("yyyyMMddTHHmmssfff") + "-" + Guid.NewGuid().ToString("N");
                        folder = Path.Combine(backups, id);
                        Directory.CreateDirectory(folder);
                        journal = new Journal { Format = 1, Id = id, Created = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz"), PluginId = current.Plugin.Id, ModulePath = current.Plugin.ModulePath, InstallPath = options.InstallPath, Portable = options.Portable, Layout = current.Plugin.Layout, IncludeConfig = current.IncludeConfig, Status = "备份中", Files = current.Files, ManagerRecord = current.ManagerRecord };
                        for (int i = 0; i < current.Files.Count; i++) {
                            var f = current.Files[i]; f.BackupName = i.ToString("D6") + ".bin";
                            string target = Path.Combine(folder, f.BackupName);
                            held[i].Position = 0;
                            using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { held[i].CopyTo(output); output.Flush(true); }
                            if (Paths.Hash(target) != f.Hash) throw new IOException("备份校验失败：" + f.Path);
                        }
                        journal.Status = "已备份，等待卸载"; Save(folder, journal);
                        CheckStopped();
                        journal.Status = "卸载中，可恢复"; Save(folder, journal); deletionStarted = true;
                        for (int i = 0; i < current.Files.Count; i++) {
                            CheckStopped();
                            if (BeforeDelete != null) BeforeDelete(i);
                            Paths.NoLinks(current.Files[i].Path);
                            if (Paths.Hash(current.Files[i].Path) != current.Files[i].Hash) throw new IOException("文件已被替换：" + current.Files[i].Path);
                            File.Delete(current.Files[i].Path);
                        }
                        CheckStopped();
                        ObsRecords.Apply(current.ManagerRecord);
                        if (AfterRecordCleanup != null) AfterRecordCleanup();
                        held.ForEach(s => s.Dispose()); held.Clear();
                        journal.Status = "已卸载"; Save(folder, journal);
                        Prune(current);
                        return folder;
                    } catch (Exception error) {
                        held.ForEach(s => s.Dispose()); held.Clear();
                        if (deletionStarted && journal != null) {
                            try { RestoreFiles(folder, journal); ObsRecords.Restore(journal.ManagerRecord); journal.Status = "失败，已回滚"; Save(folder, journal); }
                            catch (Exception recovery) {
                                journal.Status = "需要恢复";
                                try { Save(folder, journal); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                                throw new IOException("卸载未完成，部分文件需要从备份恢复：" + folder + "\n" + recovery.Message, error);
                            }
                        }
                        throw new IOException("卸载未完成" + (deletionStarted ? "，已回滚。" : "，原文件未删除。") + "\n" + error.Message, error);
                    } finally { held.ForEach(s => s.Dispose()); }
                } finally { if (acquired) mutex.ReleaseMutex(); }
            }
        }
        private static bool EqualFiles(List<FileEntry> a, List<FileEntry> b)
        {
            return a.Count == b.Count && a.Zip(b, (x, y) => Paths.Same(x.Path, y.Path) && x.Hash == y.Hash && x.Size == y.Size).All(x => x);
        }
        private static bool EqualRecord(ObsRecordChange a, ObsRecordChange b)
        {
            if (a == null || b == null) return a == null && b == null;
            return Paths.Same(a.Path, b.Path) && a.PluginId == b.PluginId && a.BeforeHash == b.BeforeHash && a.AfterHash == b.AfterHash && a.RemovedRecordsJson == b.RemovedRecordsJson;
        }
        private void CheckStopped() { if (obsRunning()) throw new IOException("请先退出 OBS，再卸载或恢复插件。"); }
        private static void Save(string folder, Journal journal)
        {
            string target = Path.Combine(folder, "manifest.json"), temp = Path.Combine(folder, "manifest.tmp");
            Paths.NoLinks(folder); Paths.NoLinks(target); Paths.NoLinks(temp);
            byte[] data = Encoding.UTF8.GetBytes(new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 }.Serialize(journal));
            using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None)) { output.Write(data, 0, data.Length); output.Flush(true); }
            if (File.Exists(target)) File.Replace(temp, target, null); else File.Move(temp, target);
        }
        public List<Journal> History()
        {
            var result = new List<Journal>();
            Paths.NoLinks(backups);
            if (!Directory.Exists(backups)) return result;
            foreach (var directory in Directory.GetDirectories(backups)) {
                string manifest = Path.Combine(directory, "manifest.json");
                if (!File.Exists(manifest)) continue;
                try {
                    Paths.NoLinks(manifest);
                    var journal = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 }.Deserialize<Journal>(File.ReadAllText(manifest));
                    if (journal != null && journal.Format == 1 && journal.Id == Path.GetFileName(directory) && Paths.Same(journal.InstallPath, options.InstallPath) && journal.Portable == options.Portable) result.Add(journal);
                } catch (ArgumentException) { } catch (InvalidOperationException) { } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            return result.OrderByDescending(j => j.Id).ToList();
        }
        public void Restore(string id)
        {
            if (!Paths.SafeId(id)) throw new IOException("无效的备份编号。");
            using (var mutex = new Mutex(false, @"Local\ObsPluginManager.FileOperations")) {
                bool acquired = false;
                try {
                    try { acquired = mutex.WaitOne(0); } catch (AbandonedMutexException) { acquired = true; }
                    if (!acquired) throw new IOException("另一项插件操作正在进行。");
                    CheckStopped();
                    var journal = History().FirstOrDefault(j => j.Id == id);
                    if (journal == null) throw new IOException("找不到当前 OBS 安装对应的备份。");
                    string folder = Path.Combine(backups, id);
                    ObsRecords.ValidateChange(options, journal.PluginId, journal.ManagerRecord);
                    ObsRecords.ValidateRestore(journal.ManagerRecord);
                    ValidateRestoreFiles(folder, journal);
                    journal.Status = "恢复中，可重试"; Save(folder, journal);
                    try {
                        CheckStopped();
                        RestoreFiles(folder, journal);
                        if (AfterRestoreFiles != null) AfterRestoreFiles();
                        CheckStopped();
                        ObsRecords.Restore(journal.ManagerRecord);
                        journal.Status = "已恢复"; Save(folder, journal);
                    } catch (Exception error) {
                        journal.Status = "需要恢复";
                        try { Save(folder, journal); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                        throw new IOException("恢复未完成，备份已保留，可重试恢复。\n" + error.Message, error);
                    }
                } finally { if (acquired) mutex.ReleaseMutex(); }
            }
        }
        private void ValidateRestoreFiles(string folder, Journal journal)
        {
            if (!Paths.SafeId(journal.PluginId) || Scanner.ProtectedId(journal.PluginId) || journal.Files == null || journal.Files.Count == 0) throw new IOException("无效的备份清单。");
            Paths.NoLinks(folder);
            var scope = RestoreScopes(journal);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < journal.Files.Count; i++) {
                var f = journal.Files[i];
                if (!seen.Add(Paths.Full(f.Path)) || f.BackupName != i.ToString("D6") + ".bin" || !scope.Any(s => s.Item2 ? Paths.Within(f.Path, s.Item1) : Paths.Same(f.Path, s.Item1))) throw new IOException("备份清单包含越界路径。");
                Paths.NoLinks(f.Path);
                string source = Path.Combine(folder, f.BackupName); Paths.NoLinks(source);
                if (Paths.Hash(source) != f.Hash) throw new IOException("备份文件校验失败：" + source);
                if (Directory.Exists(f.Path) || (File.Exists(f.Path) && Paths.Hash(f.Path) != f.Hash)) throw new IOException("原位置已存在不同内容，恢复已停止：" + f.Path);
            }
        }
        private void RestoreFiles(string folder, Journal journal)
        {
            ValidateRestoreFiles(folder, journal);
            foreach (var f in journal.Files) {
                Paths.NoLinks(f.Path);
                if (File.Exists(f.Path)) { if (Paths.Hash(f.Path) != f.Hash) throw new IOException("恢复目标已变化。"); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(f.Path));
                File.Copy(Path.Combine(folder, f.BackupName), f.Path, false);
                if (Paths.Hash(f.Path) != f.Hash) throw new IOException("恢复文件校验失败：" + f.Path);
            }
        }
        private List<Tuple<string, bool>> RestoreScopes(Journal journal)
        {
            var scope = new List<Tuple<string, bool>>();
            string id = journal.PluginId;
            string bundle = Path.Combine(options.Portable ? Path.Combine(options.InstallPath, "plugins") : options.ProgramDataPlugins, id);
            var bundleModules = new[] { Path.Combine(bundle, id + ".dll"), Path.Combine(bundle, "bin", "64bit", id + ".dll"), Path.Combine(bundle, "bin", "32bit", id + ".dll") };
            if (bundleModules.Any(p => Paths.Same(p, journal.ModulePath))) scope.Add(Tuple.Create(bundle, true));
            else {
                var legacy = new[] { "64bit", "32bit" }.Select(a => Path.Combine(options.InstallPath, "obs-plugins", a, id + ".dll"));
                if (!legacy.Any(p => Paths.Same(p, journal.ModulePath))) throw new IOException("备份模块路径不属于当前 OBS 安装。");
                foreach (var module in legacy) { scope.Add(Tuple.Create(module, false)); scope.Add(Tuple.Create(Path.ChangeExtension(module, ".pdb"), false)); }
                scope.Add(Tuple.Create(Path.Combine(options.InstallPath, "data", "obs-plugins", id), true));
            }
            if (journal.IncludeConfig) scope.Add(Tuple.Create(Path.Combine(options.ConfigPath, id), true));
            return scope;
        }
        private static void Prune(RemovalPlan plan)
        {
            var roots = new List<string>();
            roots.Add(plan.Plugin.BundlePath ?? plan.Plugin.DataPath);
            if (plan.IncludeConfig) roots.Add(plan.Plugin.ConfigPath);
            foreach (var root in roots) {
                try { PruneDirectory(root); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
        private static void PruneDirectory(string directory)
        {
            Paths.NoLinks(directory);
            if (!Directory.Exists(directory)) return;
            foreach (var child in Directory.GetDirectories(directory)) PruneDirectory(child);
            if (!Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory, false);
        }
    }
}
