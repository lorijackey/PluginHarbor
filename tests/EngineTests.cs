using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using ObsPluginManager;

internal static class EngineTests
{
    private static int failures;
    private static int total;
    private static readonly string TestRoot = Path.Combine(Environment.CurrentDirectory, "artifacts", "tests", Guid.NewGuid().ToString("N"));
    private sealed class Fixture
    {
        public string Root;
        public ScanOptions Options;
        public string Backups;
        public PluginService Service;
        public Fixture()
        {
            Root = Path.Combine(TestRoot, Guid.NewGuid().ToString("N"));
            Options = new ScanOptions { InstallPath = Path.Combine(Root, "OBS"), ProgramDataPlugins = Path.Combine(Root, "ProgramData", "plugins"), ConfigPath = Path.Combine(Root, "config", "plugin_config") };
            Directory.CreateDirectory(Options.InstallPath);
            Backups = Path.Combine(Root, "backups");
            Service = new PluginService(Options, Backups, () => false);
        }
        public string Bundle(string id, bool legacy)
        {
            string root = Path.Combine(Options.Portable ? Path.Combine(Options.InstallPath, "plugins") : Options.ProgramDataPlugins, id);
            string module = legacy ? Path.Combine(root, "bin", "64bit", id + ".dll") : Path.Combine(root, id + ".dll");
            Write(module, Module()); Write(Path.Combine(root, "data", "locale", "zh-CN.ini"), "name=test");
            Write(Path.Combine(Options.ConfigPath, id, "settings.json"), "{\"test\":true}"); return module;
        }
        public string Legacy(string id)
        {
            string module = Path.Combine(Options.InstallPath, "obs-plugins", "64bit", id + ".dll"); Write(module, Module());
            Write(Path.Combine(Options.InstallPath, "data", "obs-plugins", id, "data.txt"), "payload");
            return module;
        }
        public Plugin Plugin(string id) { return new Scanner().Scan(Options).Plugins.First(p => p.Id == id); }
        public string RecordsPath { get { return Path.Combine(Path.GetDirectoryName(Options.ConfigPath), "plugin_manager", "modules.json"); } }
        public void Records(params string[] records) { Write(RecordsPath, "[" + String.Join(",", records) + "]"); }
    }
    private static void Write(string path, string data) { Write(path, Encoding.UTF8.GetBytes(data)); }
    private static string Record(string id, bool enabled = false)
    {
        return new JavaScriptSerializer().Serialize(new { module_name = id, enabled = enabled, display_name = id, version = "1.0", id = "", sources = new object[0], outputs = new object[0], encoders = new object[0], services = new object[0] });
    }
    private static void Write(string path, byte[] data) { Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllBytes(path, data); }
    // Minimal on-disk PE image with a genuine export name table, never executed.
    private static byte[] Module(bool exports = true, bool x86 = false)
    {
        byte[] bytes = new byte[2048];
        using (var memory = new MemoryStream(bytes)) using (var w = new BinaryWriter(memory)) {
            w.Write((ushort)0x5a4d); memory.Position = 0x3c; w.Write(0x80);
            memory.Position = 0x80; w.Write(0x00004550); w.Write((ushort)(x86 ? 0x14c : 0x8664)); w.Write((ushort)1);
            memory.Position = 0x94; w.Write((ushort)(x86 ? 224 : 240)); w.Write((ushort)0x2000); w.Write((ushort)(x86 ? 0x10b : 0x20b));
            memory.Position = 0x98 + (x86 ? 96 : 112); w.Write(0x1000); w.Write(512);
            memory.Position = 0x98 + (x86 ? 224 : 240) + 8; w.Write(1024); w.Write(0x1000); w.Write(1024); w.Write(0x200);
            memory.Position = 0x200 + 24; w.Write(exports ? 3 : 1); w.Write(0); w.Write(0x1040);
            var names = exports ? new[] { "obs_module_load", "obs_module_set_pointer", "obs_module_ver" } : new[] { "ordinary_library_function" };
            int address = 0x1080;
            for (int i = 0; i < names.Length; i++) {
                memory.Position = 0x240 + 4 * i; w.Write(address);
                memory.Position = address - 0x1000 + 0x200; w.Write(Encoding.ASCII.GetBytes(names[i] + "\0")); address += 64;
            }
        }
        return bytes;
    }
    private static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
    private static void Reject(Action action, string reason)
    {
        bool rejected = false;
        try { action(); } catch (IOException) { rejected = true; } catch (UnauthorizedAccessException) { rejected = true; }
        Assert(rejected, "Expected rejection: " + reason);
    }
    private static void Test(string name, Action action)
    {
        total++;
        try { action(); Console.WriteLine("PASS " + name); }
        catch (Exception e) { failures++; Console.WriteLine("FAIL " + name + "\n" + e); }
    }
    public static int Main()
    {
        Directory.CreateDirectory(TestRoot);
        Test("PE exports distinguish modules, dependencies, x86 and malformed data", () => {
            var f = new Fixture(); string path = f.Legacy("test"); Assert(PeImage.IsObsModule(path), "x64 module missing");
            Write(path, Module(true, true)); Assert(PeImage.IsObsModule(path), "x86 module missing");
            Write(path, Module(false)); Assert(!PeImage.IsObsModule(path), "dependency misidentified");
            Write(path, "obs_module_load obs_module_ver obs_module_set_pointer"); Assert(!PeImage.IsObsModule(path), "text misidentified");
            var random = new Random(42); for (int i = 0; i < 100; i++) { var data = new byte[random.Next(0, 2048)]; random.NextBytes(data); Write(path, data); Assert(!PeImage.IsObsModule(path), "random data accepted"); }
        });
        Test("scan modern, ProgramData legacy, Program Files and protected core", () => {
            var f = new Fixture(); f.Bundle("modern", false); f.Bundle("old-bundle", true); f.Legacy("legacy");
            string core = Path.Combine(f.Options.InstallPath, "core", "future-core", "future-core.dll"); Write(core, Module());
            Write(Path.Combine(f.Options.InstallPath, "obs-plugins", "64bit", "dependency.dll"), Module(false));
            var scan = new Scanner().Scan(f.Options); Assert(scan.Plugins.Count == 4, "wrong module count"); Assert(scan.Dependencies.Count == 1, "dependency not excluded");
            Reject(() => f.Service.Preview(scan.Plugins.First(p => p.Id == "future-core"), false), "core protection");
        });
        Test("legacy builtins are protected", () => { var f = new Fixture(); f.Legacy("obs-browser"); Reject(() => f.Service.Preview(f.Plugin("obs-browser"), false), "built-in name"); });
        Test("modern uninstall and restore round-trip; config preserved", () => {
            var f = new Fixture(); string module = f.Bundle("roundtrip", false); var plan = f.Service.Preview(f.Plugin("roundtrip"), false);
            string backup = f.Service.Remove(plan); Assert(!File.Exists(module), "module remains"); Assert(!Directory.Exists(Path.GetDirectoryName(module)), "empty bundle remains");
            Assert(File.Exists(Path.Combine(f.Options.ConfigPath, "roundtrip", "settings.json")), "config deleted");
            Assert(File.Exists(Path.Combine(backup, "manifest.json")), "journal missing"); f.Service.Restore(Path.GetFileName(backup));
            Assert(plan.Files.All(p => File.Exists(p.Path) && Paths.Hash(p.Path) == p.Hash), "restore mismatch");
        });
        Test("optional config cleanup and recovery", () => {
            var f = new Fixture(); f.Bundle("with-config", true); var plan = f.Service.Preview(f.Plugin("with-config"), true);
            Assert(plan.Files.Any(p => p.Role == "插件配置"), "config missing from plan"); string backup = f.Service.Remove(plan);
            Assert(!Directory.Exists(Path.Combine(f.Options.ConfigPath, "with-config")), "config remains"); f.Service.Restore(Path.GetFileName(backup)); Assert(plan.Files.All(p => File.Exists(p.Path)), "files missing");
        });
        Test("legacy exact ownership excludes shared dependencies and adjacent plugin", () => {
            var f = new Fixture(); string module = f.Legacy("legacy"); f.Legacy("neighbor");
            string dep = Path.Combine(Path.GetDirectoryName(module), "shared.dll"); Write(dep, Module(false)); Write(Path.ChangeExtension(module, ".pdb"), "symbols");
            var plan = f.Service.Preview(f.Plugin("legacy"), false); Assert(plan.Files.Count == 3, "wrong file set"); f.Service.Remove(plan);
            Assert(File.Exists(dep) && File.Exists(f.Plugin("neighbor").ModulePath), "unrelated files affected");
        });
        Test("stale preview rejects changed content", () => {
            var f = new Fixture(); f.Bundle("stale", false); var plan = f.Service.Preview(f.Plugin("stale"), false);
            Write(plan.Files.First(p => p.Path.EndsWith(".ini")).Path, "changed"); Reject(() => f.Service.Remove(plan), "stale hash"); Assert(File.Exists(plan.Plugin.ModulePath), "module deleted");
        });
        Test("legacy x86 and x64 share one uninstall plan and restore together", () => {
            var f = new Fixture(); string x64 = f.Legacy("dual"); string x86 = Path.Combine(f.Options.InstallPath, "obs-plugins", "32bit", "dual.dll"); Write(x86, Module(true, true));
            var scan = new Scanner().Scan(f.Options); Assert(scan.Plugins.Count == 1, "architectures duplicated");
            var plan = f.Service.Preview(scan.Plugins.Single(), false); Assert(plan.Files.Count == 3, "one architecture omitted");
            string backup = f.Service.Remove(plan); Assert(!File.Exists(x86) && !File.Exists(x64), "architecture remains");
            f.Service.Restore(Path.GetFileName(backup)); Assert(File.Exists(x86) && File.Exists(x64), "architecture not restored");
        });
        Test("backup directory cannot overlap resources or config", () => {
            var f = new Fixture(); f.Legacy("overlap"); var plugin = f.Plugin("overlap");
            var service = new PluginService(f.Options, Path.Combine(plugin.DataPath, "backup"), () => false);
            Reject(() => service.Preview(plugin, false), "backup inside data");
        });
        Test("stale preview rejects new file", () => {
            var f = new Fixture(); string module = f.Bundle("new-file", false); var plan = f.Service.Preview(f.Plugin("new-file"), false);
            Write(Path.Combine(Path.GetDirectoryName(module), "new.txt"), "new"); Reject(() => f.Service.Remove(plan), "file set changed");
        });
        Test("mid-operation failure rolls back every removed file", () => {
            var f = new Fixture(); f.Bundle("rollback", false); var plan = f.Service.Preview(f.Plugin("rollback"), true);
            f.Service.BeforeDelete = i => { if (i == 1) throw new IOException("simulated failure"); };
            Reject(() => f.Service.Remove(plan), "injected error"); Assert(plan.Files.All(p => File.Exists(p.Path) && Paths.Hash(p.Path) == p.Hash), "rollback failed"); Assert(f.Service.History().Single().Status == "失败，已回滚", "wrong recovery status");
        });
        Test("OBS running blocks removal and restore", () => {
            var f = new Fixture(); f.Bundle("running", false); var plan = f.Service.Preview(f.Plugin("running"), false);
            var blocked = new PluginService(f.Options, f.Backups, () => true); Reject(() => blocked.Remove(plan), "OBS running");
            string backup = f.Service.Remove(plan); Reject(() => blocked.Restore(Path.GetFileName(backup)), "OBS running restore");
        });
        Test("duplicate installations cannot clear shared config", () => {
            var f = new Fixture(); f.Bundle("duplicate", false); f.Legacy("duplicate"); Reject(() => f.Service.Preview(f.Plugin("duplicate"), true), "duplicate config");
            Assert(f.Service.Preview(f.Plugin("duplicate"), false).Files.Count > 0, "duplicate install not manageable");
        });
        Test("bundle containing multiple modules cannot be removed", () => {
            var f = new Fixture(); string module = f.Bundle("multi", false); Write(Path.Combine(Path.GetDirectoryName(module), "second.dll"), Module()); Reject(() => f.Service.Preview(f.Plugin("multi"), false), "shared bundle");
        });
        Test("restore refuses to overwrite changed file", () => {
            var f = new Fixture(); string module = f.Bundle("conflict", false); var plan = f.Service.Preview(f.Plugin("conflict"), false); string backup = f.Service.Remove(plan);
            Write(module, "newer plugin"); Reject(() => f.Service.Restore(Path.GetFileName(backup)), "restore conflict"); Assert(File.ReadAllText(module) == "newer plugin", "new file overwritten");
        });
        Test("corrupt backup is rejected before restoration", () => {
            var f = new Fixture(); string module = f.Bundle("corrupt", false); string backup = f.Service.Remove(f.Service.Preview(f.Plugin("corrupt"), false)); Write(Path.Combine(backup, "000000.bin"), "corrupt");
            Reject(() => f.Service.Restore(Path.GetFileName(backup)), "corrupt backup"); Assert(!File.Exists(module), "partial restore");
        });
        Test("tampered manifest cannot restore outside plugin scope", () => {
            var f = new Fixture(); f.Bundle("tamper", false); string backup = f.Service.Remove(f.Service.Preview(f.Plugin("tamper"), false));
            string manifest = Path.Combine(backup, "manifest.json"); var json = new JavaScriptSerializer(); var journal = json.Deserialize<Journal>(File.ReadAllText(manifest)); journal.Files[0].Path = Path.Combine(f.Root, "outside.txt"); File.WriteAllText(manifest, json.Serialize(journal));
            Reject(() => f.Service.Restore(Path.GetFileName(backup)), "outside scope"); Assert(!File.Exists(journal.Files[0].Path), "out of scope write");
        });
        Test("portable mode ignores global plugins", () => {
            var f = new Fixture(); f.Bundle("global", false); f.Options.Portable = true; f.Bundle("portable", false);
            var scan = new Scanner().Scan(f.Options); Assert(scan.Plugins.Count == 1 && scan.Plugins[0].Id == "portable", "global scanned in portable mode");
        });
        Test("locked file aborts without mutation", () => {
            var f = new Fixture(); string module = f.Bundle("locked", false); var plan = f.Service.Preview(f.Plugin("locked"), false);
            using (var held = new FileStream(module, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Reject(() => f.Service.Remove(plan), "file locked");
            Assert(plan.Files.All(p => File.Exists(p.Path)), "files affected");
        });
        Test("path boundary and relative drive path protection", () => {
            Assert(!Paths.Within(@"C:\plugins-other\file", @"C:\plugins"), "prefix collision"); Assert(Paths.Within(@"C:\plugins\test", @"C:\plugins"), "child missing"); Reject(() => Paths.Full("C:relative"), "drive relative"); Reject(() => Paths.Full(@"C:\file:stream"), "ADS");
        });
        Test("deleting a completed backup leaves installed plugins and other backups unchanged", () => {
            var f = new Fixture(); string first = f.Bundle("backup-one", false); string second = f.Bundle("backup-two", false);
            string backupOne = f.Service.Remove(f.Service.Preview(f.Plugin("backup-one"), false));
            string backupTwo = f.Service.Remove(f.Service.Preview(f.Plugin("backup-two"), false));
            f.Service.Restore(Path.GetFileName(backupOne)); string hash = Paths.Hash(first);
            f.Service.DeleteBackup(Path.GetFileName(backupOne));
            Assert(!Directory.Exists(backupOne), "backup remains"); Assert(File.Exists(first) && Paths.Hash(first) == hash, "installed plugin changed");
            Assert(!File.Exists(second) && Directory.Exists(backupTwo), "other backup or plugin changed");
            f.Service.DeleteBackup(Path.GetFileName(backupTwo)); Assert(f.Service.History().Count == 0, "history not refreshed");
        });
        Test("backup deletion rejects unfinished status and traversal", () => {
            var f = new Fixture(); f.Bundle("pending", false); string backup = f.Service.Remove(f.Service.Preview(f.Plugin("pending"), false));
            var json = new JavaScriptSerializer(); string manifest = Path.Combine(backup, "manifest.json");
            var journal = json.Deserialize<Journal>(File.ReadAllText(manifest)); journal.Status = "需要恢复"; File.WriteAllText(manifest, json.Serialize(journal));
            Reject(() => f.Service.DeleteBackup(journal.Id), "pending recovery"); Assert(Directory.Exists(backup), "backup removed");
            Reject(() => f.Service.DeleteBackup(".."), "parent traversal"); Reject(() => f.Service.DeleteBackup("..\\escape"), "relative traversal");
        });
        Test("backup folder entry resolves only current installation backups", () => {
            var f = new Fixture(); Assert(Paths.Same(f.Service.GetBackupFolder(null), f.Backups) && Directory.Exists(f.Backups), "root missing");
            f.Bundle("folder", false); string backup = f.Service.Remove(f.Service.Preview(f.Plugin("folder"), false));
            Assert(Paths.Same(f.Service.GetBackupFolder(Path.GetFileName(backup)), backup), "wrong backup folder");
            var other = new ScanOptions { InstallPath = Path.Combine(f.Root, "other-obs"), ProgramDataPlugins = f.Options.ProgramDataPlugins, ConfigPath = f.Options.ConfigPath };
            var service = new PluginService(other, f.Backups, () => false); Reject(() => service.DeleteBackup(Path.GetFileName(backup)), "different installation");
        });
        Test("OBS manager record is cleaned with uninstall and merged on restore", () => {
            var f = new Fixture(); f.Bundle("catalog", false); f.Records(Record("catalog"), Record("neighbor"));
            var plan = f.Service.Preview(f.Plugin("catalog"), false); Assert(plan.ManagerRecordCount == 1, "record not previewed");
            string backup = f.Service.Remove(plan); string after = File.ReadAllText(f.RecordsPath);
            Assert(!after.Contains("catalog") && after.Contains("neighbor"), "wrong record removed");
            f.Records(Record("neighbor", true), Record("later", true));
            f.Service.Restore(Path.GetFileName(backup));
            var rows = new JavaScriptSerializer().Deserialize<List<Dictionary<string, object>>>(File.ReadAllText(f.RecordsPath));
            Assert(rows.Count == 3, "other records lost"); Assert((bool)rows.Single(r => (string)r["module_name"] == "neighbor")["enabled"], "later setting overwritten");
            Assert(!(bool)rows.Single(r => (string)r["module_name"] == "catalog")["enabled"], "original disabled state lost");
        });
        Test("same-name alternate installation retains shared OBS manager state", () => {
            var f = new Fixture(); f.Bundle("duplicate-record", false); f.Legacy("duplicate-record"); f.Records(Record("duplicate-record"));
            var plan = f.Service.Preview(f.Plugin("duplicate-record"), false); Assert(plan.ManagerRecordCount == 0, "shared record selected");
            f.Service.Remove(plan); Assert(File.ReadAllText(f.RecordsPath).Contains("duplicate-record"), "shared record removed");
            plan = f.Service.Preview(f.Plugin("duplicate-record"), false); Assert(plan.ManagerRecordCount == 1, "last copy not selected"); f.Service.Remove(plan);
            Assert(!File.ReadAllText(f.RecordsPath).Contains("duplicate-record"), "last copy record remains");
        });
        Test("changed OBS manager state invalidates preview before file deletion", () => {
            var f = new Fixture(); string module = f.Bundle("stale-record", false); f.Records(Record("stale-record"));
            var plan = f.Service.Preview(f.Plugin("stale-record"), false); f.Records(Record("stale-record", true));
            Reject(() => f.Service.Remove(plan), "record changed"); Assert(File.Exists(module), "plugin removed");
        });
        Test("failure after manager cleanup restores files and removed state", () => {
            var f = new Fixture(); f.Bundle("record-rollback", false); f.Records(Record("record-rollback"), Record("neighbor"));
            var plan = f.Service.Preview(f.Plugin("record-rollback"), false); f.Service.AfterRecordCleanup = () => { throw new IOException("simulated journal failure"); };
            Reject(() => f.Service.Remove(plan), "post-cleanup failure");
            Assert(plan.Files.All(p => File.Exists(p.Path) && Paths.Hash(p.Path) == p.Hash), "file rollback failed");
            string records = File.ReadAllText(f.RecordsPath); Assert(records.Contains("record-rollback") && records.Contains("neighbor"), "record rollback failed");
        });
        Test("metadata conflict rejects restore before copying plugin files", () => {
            var f = new Fixture(); string module = f.Bundle("record-conflict", false); f.Records(Record("record-conflict"));
            string backup = f.Service.Remove(f.Service.Preview(f.Plugin("record-conflict"), false)); f.Records(Record("record-conflict", true));
            Reject(() => f.Service.Restore(Path.GetFileName(backup)), "record conflict"); Assert(!File.Exists(module), "partial file restore");
        });
        Test("malformed or unknown OBS record schema blocks uninstall", () => {
            var f = new Fixture(); string module = f.Bundle("bad-record", false); Write(f.RecordsPath, "{broken");
            Reject(() => f.Service.Preview(f.Plugin("bad-record"), false), "invalid JSON");
            Write(f.RecordsPath, "{\"modules\":[]}"); Reject(() => f.Service.Preview(f.Plugin("bad-record"), false), "unknown schema"); Assert(File.Exists(module), "plugin modified");
        });
        Test("tampered OBS record path cannot modify unrelated file on restore", () => {
            var f = new Fixture(); string module = f.Bundle("record-tamper", false); f.Records(Record("record-tamper"));
            string backup = f.Service.Remove(f.Service.Preview(f.Plugin("record-tamper"), false)); var json = new JavaScriptSerializer();
            string manifest = Path.Combine(backup, "manifest.json"); var journal = json.Deserialize<Journal>(File.ReadAllText(manifest));
            string other = Path.Combine(f.Root, "unrelated.json"); Write(other, "[]"); journal.ManagerRecord.Path = other; File.WriteAllText(manifest, json.Serialize(journal));
            Reject(() => f.Service.Restore(Path.GetFileName(backup)), "manager path escape"); Assert(File.ReadAllText(other) == "[]" && !File.Exists(module), "unrelated path modified");
        });
        Test("old backup without manager metadata still restores", () => {
            var f = new Fixture(); string module = f.Bundle("old-backup", false); string backup = f.Service.Remove(f.Service.Preview(f.Plugin("old-backup"), false));
            string manifest = Path.Combine(backup, "manifest.json"); var json = new JavaScriptSerializer(); var raw = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(manifest)); raw.Remove("ManagerRecord");
            File.WriteAllText(manifest, json.Serialize(raw)); f.Service.Restore(Path.GetFileName(backup)); Assert(File.Exists(module), "old backup not restored");
        });
        Test("interrupted restore protects its backup and can be retried", () => {
            var f = new Fixture(); f.Bundle("restore-retry", false); f.Records(Record("restore-retry"));
            string backup = f.Service.Remove(f.Service.Preview(f.Plugin("restore-retry"), false)); string id = Path.GetFileName(backup);
            f.Service.AfterRestoreFiles = () => { throw new IOException("simulated failure before restoring metadata"); };
            Reject(() => f.Service.Restore(id), "partial restore");
            Assert(f.Service.History().Single().Status == "需要恢复", "recovery state not recorded");
            Reject(() => f.Service.DeleteBackup(id), "partial restore backup protected");
            f.Service.AfterRestoreFiles = null; f.Service.Restore(id); Assert(f.Service.History().Single().Status == "已恢复", "retry failed");
            Assert(File.ReadAllText(f.RecordsPath).Contains("restore-retry"), "record not recovered");
        });
        Test("custom manager location and portable fallback follow OBS settings", () => {
            var f = new Fixture(); f.Bundle("custom-path", false);
            string custom = Path.Combine(f.Root, "custom-settings"); Directory.CreateDirectory(custom);
            Write(Path.Combine(Path.GetDirectoryName(f.Options.ConfigPath), "global.ini"), "[Locations]\nPluginManagerSettings=" + custom.Replace("\\", "\\\\") + "\n");
            string target = Path.Combine(custom, "obs-studio", "plugin_manager", "modules.json"); Write(target, "[" + Record("custom-path") + "]");
            var plan = f.Service.Preview(f.Plugin("custom-path"), false); Assert(Paths.Same(plan.ManagerRecord.Path, target), "custom path ignored");
            string backup = f.Service.Remove(plan); Assert(!File.ReadAllText(target).Contains("custom-path"), "custom state remains");
            f.Service.Restore(Path.GetFileName(backup)); Assert(File.ReadAllText(target).Contains("custom-path"), "custom state not restored");
            f.Options.Portable = true; Assert(Paths.Same(ObsRecords.ResolvePath(f.Options), f.RecordsPath), "portable followed external settings");
        });
        Test("unrelated records preserve unknown metadata verbatim", () => {
            var f = new Fixture(); f.Bundle("known", false);
            string neighbor = Record("neighbor"); neighbor = neighbor.Substring(0, neighbor.Length - 1) + ",\"future\":{\"number\":12345678901234567890,\"text\":\"原样保留\"}}";
            f.Records(Record("known"), neighbor);
            string backup = f.Service.Remove(f.Service.Preview(f.Plugin("known"), false)); Assert(File.ReadAllText(f.RecordsPath).Contains(neighbor), "unknown fields changed");
            f.Service.Restore(Path.GetFileName(backup)); Assert(File.ReadAllText(f.RecordsPath).Contains(neighbor), "unknown fields changed on restore");
        });
        Test("language preference persists independently of backup state", () => {
            var f = new Fixture(); string settings = Path.Combine(f.Root, "settings.json");
            Texts.Save(true, settings); Texts.IsEnglish = false; Texts.Load(settings);
            Assert(Texts.IsEnglish && new Plugin { IsProtected = true }.Kind == "Built-in · Protected", "English preference not applied");
            var journal = new Journal { Status = "已卸载" }; Assert(journal.CanDelete && journal.Display.Contains("Uninstalled"), "translation changed state semantics");
            Texts.Save(false, settings); Texts.IsEnglish = true; Texts.Load(settings); Assert(!Texts.IsEnglish && journal.CanDelete, "Chinese preference not restored");
        });
        Test("backup deletion rejects another active file operation", () => {
            var f = new Fixture(); f.Bundle("busy-backup", false); string backup = f.Service.Remove(f.Service.Preview(f.Plugin("busy-backup"), false));
            using (var ready = new System.Threading.ManualResetEvent(false)) using (var release = new System.Threading.ManualResetEvent(false)) {
                var thread = new System.Threading.Thread(() => { using (var mutex = new System.Threading.Mutex(false, @"Local\ObsPluginManager.FileOperations")) { mutex.WaitOne(); ready.Set(); release.WaitOne(); mutex.ReleaseMutex(); } });
                thread.Start(); ready.WaitOne();
                try { Reject(() => f.Service.DeleteBackup(Path.GetFileName(backup)), "operation mutex"); Assert(Directory.Exists(backup), "backup removed while busy"); }
                finally { release.Set(); thread.Join(); }
            }
        });
        Test("directory junction is blocked during scan and restore", () => {
            var f = new Fixture(); string module = f.Bundle("junction", false); var plugin = f.Plugin("junction");
            string backup = f.Service.Remove(f.Service.Preview(plugin, false));
            string external = Path.Combine(f.Root, "unrelated"); Directory.CreateDirectory(external); Write(Path.Combine(external, "keep.txt"), "untouched");
            string junction = Path.GetDirectoryName(module);
            string script = "New-Item -ItemType Junction -Path '" + junction.Replace("'", "''") + "' -Target '" + external.Replace("'", "''") + "' -ErrorAction Stop | Out-Null";
            var start = new System.Diagnostics.ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(script))) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
            using (var process = System.Diagnostics.Process.Start(start)) { string error = process.StandardError.ReadToEnd(); process.WaitForExit(); Assert(process.ExitCode == 0, "junction creation failed: " + error); }
            var scan = new Scanner().Scan(f.Options); Assert(scan.Warnings.Any(w => w.Contains("目录联接")), "junction not reported");
            Reject(() => f.Service.Restore(Path.GetFileName(backup)), "junction restore");
            Assert(Directory.GetFiles(external).Length == 1 && File.ReadAllText(Path.Combine(external, "keep.txt")) == "untouched", "external target changed");
            string backupLink = Path.Combine(backup, "linked-folder");
            script = "New-Item -ItemType Junction -Path '" + backupLink.Replace("'", "''") + "' -Target '" + external.Replace("'", "''") + "' -ErrorAction Stop | Out-Null";
            start.Arguments = "-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            using (var process = System.Diagnostics.Process.Start(start)) { string error = process.StandardError.ReadToEnd(); process.WaitForExit(); Assert(process.ExitCode == 0, "backup junction creation failed: " + error); }
            Reject(() => f.Service.DeleteBackup(Path.GetFileName(backup)), "backup junction");
            Assert(File.Exists(Path.Combine(backup, "000000.bin")) && File.Exists(Path.Combine(backup, "manifest.json")), "backup partially deleted before link rejection");
            Assert(File.ReadAllText(Path.Combine(external, "keep.txt")) == "untouched", "linked data deleted");
        });
        Console.WriteLine("\n" + (total - failures) + "/" + total + " passed. Fixtures: " + TestRoot);
        return failures == 0 ? 0 : 1;
    }
}
