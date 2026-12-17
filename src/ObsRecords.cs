using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace ObsPluginManager
{
    // Journal payload: only removed module records, never a whole shared config snapshot.
    public sealed class ObsRecordChange
    {
        public string Path { get; set; }
        public string PluginId { get; set; }
        public string BeforeHash { get; set; }
        public string RemovedRecordsJson { get; set; }
        public string AfterHash { get; set; }
        public int Count { get { return ObsRecords.CountRecords(RemovedRecordsJson); } }
    }

    // OBS 33.0.3: frontend/plugin-manager/PluginManager.cpp keys modules by module_name.
    // Paths come from OBSApp.cpp Locations/PluginManagerSettings; portable mode ignores overrides.
    public static class ObsRecords
    {
        private const int MaxBytes = 16 * 1024 * 1024;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private sealed class Record
        {
            public string Raw;
            public Dictionary<string, object> Values;
            public string Name { get { return (string)Values["module_name"]; } }
        }
        private sealed class Snapshot
        {
            public string Hash;
            public List<Record> Records;
        }
        private static JavaScriptSerializer Serializer()
        { return new JavaScriptSerializer { MaxJsonLength = MaxBytes, RecursionLimit = 64 }; }

        public static string ResolvePath(ScanOptions options)
        {
            string configRoot = System.IO.Path.GetDirectoryName(Paths.Full(options.ConfigPath));
            if (String.IsNullOrEmpty(configRoot)) throw new IOException("无法确定 OBS 插件管理器配置目录。");
            Paths.NoLinks(configRoot);
            string root = configRoot;
            string globalIni = System.IO.Path.Combine(configRoot, "global.ini");
            if (!options.Portable) {
                Paths.NoLinks(globalIni);
                if (File.Exists(globalIni)) {
                    string setting = ReadLocation(globalIni);
                    if (!String.IsNullOrEmpty(setting)) {
                        // OBS falls back to its default when a configured base location does not exist.
                        // Reject non-local/ambiguous paths rather than writing a guessed location.
                        string basePath = Paths.Full(setting);
                        Paths.NoLinks(basePath);
                        if (Directory.Exists(basePath)) root = System.IO.Path.Combine(basePath, "obs-studio");
                    }
                }
            }
            string path = Paths.Full(System.IO.Path.Combine(root, "plugin_manager", "modules.json"));
            Paths.NoLinks(path);
            return path;
        }

        private static string ReadLocation(string path)
        {
            string section = "";
            string value = null;
            foreach (string original in ReadUtf8(path).Split('\n')) {
                string line = original.TrimEnd('\r');
                string trimmed = line.TrimStart();
                if (trimmed.StartsWith("#", StringComparison.Ordinal) || trimmed.StartsWith(";", StringComparison.Ordinal) || trimmed.Length == 0) continue;
                if (trimmed.StartsWith("[", StringComparison.Ordinal)) {
                    int close = trimmed.IndexOf(']');
                    section = close > 0 ? trimmed.Substring(1, close - 1) : "";
                    continue;
                }
                if (section != "Locations") continue;
                int equals = trimmed.IndexOf('=');
                if (equals < 0 || trimmed.Substring(0, equals) != "PluginManagerSettings") continue;
                if (value != null) throw new IOException("OBS 插件管理器配置位置有重复定义，已停止清理记录。");
                value = UnescapeIni(trimmed.Substring(equals + 1));
            }
            return value;
        }

        private static string UnescapeIni(string value)
        {
            var result = new StringBuilder();
            for (int i = 0; i < value.Length; i++) {
                char current = value[i];
                if (current == '\\' && i + 1 < value.Length) {
                    char next = value[i + 1];
                    if (next == '\\') { current = '\\'; i++; }
                    else if (next == 'r') { current = '\r'; i++; }
                    else if (next == 'n') { current = '\n'; i++; }
                }
                result.Append(current);
            }
            return result.ToString();
        }

        public static ObsRecordChange Preview(ScanOptions options, string pluginId, bool removeSharedRecord)
        {
            if (!removeSharedRecord) return null;
            if (!Paths.SafeId(pluginId) || Scanner.ProtectedId(pluginId)) throw new IOException("无效的 OBS 插件记录名称。");
            string path = ResolvePath(options);
            Snapshot snapshot = ReadSnapshot(path);
            if (snapshot.Hash == null) return null;
            var removed = snapshot.Records.Where(r => SameName(r.Name, pluginId)).ToList();
            if (removed.Count == 0) return null;
            string after = Join(snapshot.Records.Where(r => !SameName(r.Name, pluginId)));
            return new ObsRecordChange { Path = path, PluginId = pluginId, BeforeHash = snapshot.Hash, RemovedRecordsJson = Join(removed), AfterHash = Hash(Utf8.GetBytes(after)) };
        }

        public static void ValidateChange(ScanOptions options, string expectedPluginId, ObsRecordChange change)
        {
            if (change == null) return;
            ValidatePayload(change);
            if (!SameName(change.PluginId, expectedPluginId) || !Paths.Same(change.Path, ResolvePath(options)))
                throw new IOException("备份中的 OBS 插件记录路径或插件名称不匹配。");
        }

        public static void Apply(ObsRecordChange change)
        {
            if (change == null) return;
            var expected = ValidatePayload(change);
            Snapshot snapshot = ReadSnapshot(change.Path);
            if (snapshot.Hash != change.BeforeHash) throw new IOException("OBS 插件管理器记录在预览后已变化，请重新预览。");
            var actual = snapshot.Records.Where(r => SameName(r.Name, change.PluginId)).ToList();
            if (!EquivalentSets(actual, expected)) throw new IOException("待清理的 OBS 插件记录与预览不符。");
            string after = Join(snapshot.Records.Where(r => !SameName(r.Name, change.PluginId)));
            if (Hash(Utf8.GetBytes(after)) != change.AfterHash) throw new IOException("OBS 插件记录清理内容校验失败。");
            WriteAtomic(change.Path, after, change.BeforeHash);
        }

        public static void ValidateRestore(ObsRecordChange change)
        {
            if (change == null) return;
            var expected = ValidatePayload(change);
            Snapshot snapshot = ReadSnapshot(change.Path);
            MergeForRestore(snapshot.Records, expected, change.PluginId);
        }

        public static void Restore(ObsRecordChange change)
        {
            if (change == null) return;
            var expected = ValidatePayload(change);
            Snapshot snapshot = ReadSnapshot(change.Path);
            List<Record> merged = MergeForRestore(snapshot.Records, expected, change.PluginId);
            if (merged == null) return; // Already present with identical contents; no write.
            WriteAtomic(change.Path, Join(merged), snapshot.Hash);
        }

        private static List<Record> MergeForRestore(List<Record> current, List<Record> removed, string pluginId)
        {
            var existing = current.Where(r => SameName(r.Name, pluginId)).ToList();
            if (existing.Count > 0) {
                if (EquivalentSets(existing, removed)) return null;
                throw new IOException("OBS 中已有不同的同名插件记录，恢复已停止以避免覆盖：" + pluginId);
            }
            var merged = new List<Record>(current);
            merged.AddRange(removed);
            return merged;
        }

        public static int CountRecords(string json)
        { return String.IsNullOrEmpty(json) ? 0 : Parse(json).Count; }

        private static List<Record> ValidatePayload(ObsRecordChange change)
        {
            if (String.IsNullOrEmpty(change.Path) || !Paths.SafeId(change.PluginId) || Scanner.ProtectedId(change.PluginId) || !ValidHash(change.BeforeHash) || !ValidHash(change.AfterHash))
                throw new IOException("无效的 OBS 插件记录备份。");
            Paths.NoLinks(change.Path);
            var records = Parse(change.RemovedRecordsJson);
            if (records.Count == 0 || records.Any(r => !SameName(r.Name, change.PluginId))) throw new IOException("备份包含其他插件的 OBS 管理记录。");
            return records;
        }
        private static bool ValidHash(string value)
        { return value != null && value.Length == 64 && value.All(c => (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F')); }
        private static bool SameName(string a, string b)
        { return String.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        private static Snapshot ReadSnapshot(string path)
        {
            Paths.NoLinks(path);
            if (Directory.Exists(path)) throw new IOException("OBS 插件管理器记录路径不是文件。");
            if (!File.Exists(path)) return new Snapshot { Hash = null, Records = new List<Record>() };
            byte[] bytes = ReadBytes(path);
            return new Snapshot { Hash = Hash(bytes), Records = Parse(Decode(bytes)) };
        }
        private static byte[] ReadBytes(string path)
        {
            using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                if (input.Length > MaxBytes) throw new IOException("OBS 插件记录文件过大，已停止自动处理。");
                using (var output = new MemoryStream()) { input.CopyTo(output); return output.ToArray(); }
            }
        }
        private static string ReadUtf8(string path) { return Decode(ReadBytes(path)); }
        private static string Decode(byte[] bytes)
        {
            try {
                string json = Utf8.GetString(bytes);
                return json.Length > 0 && json[0] == '\uFEFF' ? json.Substring(1) : json;
            } catch (DecoderFallbackException e) { throw new IOException("OBS 插件配置不是有效的 UTF-8 文件。", e); }
        }
        private static string Hash(byte[] bytes)
        { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", ""); }

        private static List<Record> Parse(string json)
        {
            if (String.IsNullOrWhiteSpace(json)) throw new IOException("OBS 插件管理器记录为空或格式未知，已停止自动处理。");
            new JsonSyntax(json).Validate();
            object[] array;
            try { array = Serializer().DeserializeObject(json) as object[]; }
            catch (ArgumentException e) { throw new IOException("OBS 插件管理器记录不是有效的 JSON。", e); }
            catch (InvalidOperationException e) { throw new IOException("OBS 插件管理器记录不是有效的 JSON。", e); }
            if (array == null) throw new IOException("OBS 插件管理器记录结构未知，已停止自动处理。");
            List<string> parts = SplitArray(json);
            if (parts.Count != array.Length) throw new IOException("OBS 插件管理器记录结构未知，已停止自动处理。");
            var result = new List<Record>();
            for (int i = 0; i < array.Length; i++) {
                var record = array[i] as Dictionary<string, object>;
                if (record == null) throw new IOException("OBS 插件管理器包含无效的插件记录。");
                foreach (string key in new[] { "module_name", "display_name", "id", "version" }) {
                    object value;
                    if (!record.TryGetValue(key, out value) || !(value is string)) throw new IOException("OBS 插件管理器记录字段缺失或类型未知：" + key);
                }
                object enabled;
                if (!record.TryGetValue("enabled", out enabled) || !(enabled is bool) || !Paths.SafeId((string)record["module_name"]))
                    throw new IOException("OBS 插件管理器记录包含无效名称或启用状态。");
                foreach (string key in new[] { "sources", "outputs", "encoders", "services" }) {
                    object value;
                    if (!record.TryGetValue(key, out value) || !(value is object[]) || ((object[])value).Any(v => !(v is string)))
                        throw new IOException("OBS 插件管理器记录字段缺失或类型未知：" + key);
                }
                result.Add(new Record { Raw = parts[i], Values = record });
            }
            return result;
        }

        // Keep each record's original text, including unknown future fields and number precision.
        private static List<string> SplitArray(string json)
        {
            string text = json.Trim();
            if (text.Length < 2 || text[0] != '[' || text[text.Length - 1] != ']') throw new IOException("OBS 插件管理器记录必须是 JSON 数组。");
            var records = new List<string>();
            int start = 1, depth = 0;
            bool quoted = false, escaped = false;
            for (int i = 1; i < text.Length; i++) {
                char ch = text[i];
                if (quoted) { if (escaped) escaped = false; else if (ch == '\\') escaped = true; else if (ch == '"') quoted = false; continue; }
                if (ch == '"') { quoted = true; continue; }
                if ((ch == ',' || ch == ']') && depth == 0) {
                    string part = text.Substring(start, i - start).Trim();
                    if (part.Length > 0) records.Add(part);
                    start = i + 1;
                    continue;
                }
                if (ch == '{' || ch == '[') depth++;
                if (ch == '}' || ch == ']') depth--;
            }
            return records;
        }

        // JavaScriptSerializer accepts some JavaScript extensions; enforce JSON syntax first.
        private sealed class JsonSyntax
        {
            private readonly string text;
            private int index;
            public JsonSyntax(string text) { this.text = text; }
            public void Validate() { Value(0); White(); if (index != text.Length) Fail(); }
            private static void Fail() { throw new IOException("OBS 插件管理器记录不是有效的 JSON。"); }
            private void White() { while (index < text.Length && (text[index] == ' ' || text[index] == '\t' || text[index] == '\r' || text[index] == '\n')) index++; }
            private bool Take(char value) { White(); if (index < text.Length && text[index] == value) { index++; return true; } return false; }
            private void Need(char value) { if (!Take(value)) Fail(); }
            private string StringToken()
            {
                White(); int start = index; Need('"');
                while (index < text.Length) {
                    char current = text[index++];
                    if (current == '"') return text.Substring(start, index - start);
                    if (current < 0x20) Fail();
                    if (current != '\\') continue;
                    if (index == text.Length) Fail();
                    char escape = text[index++];
                    if (escape == 'u') {
                        for (int i = 0; i < 4; i++) {
                            if (index >= text.Length || !Uri.IsHexDigit(text[index++])) Fail();
                        }
                    } else if ("\"\\/bfnrt".IndexOf(escape) < 0) Fail();
                }
                Fail(); return null;
            }
            private void Digits()
            {
                int start = index;
                while (index < text.Length && text[index] >= '0' && text[index] <= '9') index++;
                if (index == start) Fail();
            }
            private void Value(int depth)
            {
                if (depth > 64) Fail();
                White(); if (index >= text.Length) Fail();
                char ch = text[index];
                if (ch == '"') { StringToken(); return; }
                if (Take('{')) {
                    var names = new HashSet<string>(StringComparer.Ordinal);
                    if (Take('}')) return;
                    do {
                        string key;
                        try { key = Serializer().Deserialize<string>(StringToken()); }
                        catch (ArgumentException) { Fail(); return; }
                        if (!names.Add(key)) throw new IOException("OBS 插件管理器记录含重复字段，已停止自动处理。");
                        Need(':'); Value(depth + 1);
                        if (Take('}')) return;
                        Need(',');
                    } while (true);
                }
                if (Take('[')) {
                    if (Take(']')) return;
                    do { Value(depth + 1); if (Take(']')) return; Need(','); } while (true);
                }
                foreach (string literal in new[] { "true", "false", "null" }) {
                    if (index + literal.Length <= text.Length && String.CompareOrdinal(text, index, literal, 0, literal.Length) == 0) { index += literal.Length; return; }
                }
                if (index < text.Length && text[index] == '-') index++;
                if (index >= text.Length) Fail();
                if (text[index] == '0') index++; else { if (text[index] < '1' || text[index] > '9') Fail(); Digits(); }
                if (index < text.Length && text[index] == '.') { index++; Digits(); }
                if (index < text.Length && (text[index] == 'e' || text[index] == 'E')) { index++; if (index < text.Length && (text[index] == '+' || text[index] == '-')) index++; Digits(); }
            }
        }

        private static string Join(IEnumerable<Record> records)
        { return "[\n" + String.Join(",\n", records.Select(r => r.Raw)) + "\n]\n"; }

        private static bool EquivalentSets(List<Record> left, List<Record> right)
        {
            if (left.Count != right.Count) return false;
            var remaining = new List<Record>(right);
            foreach (var record in left) {
                int index = remaining.FindIndex(r => Equivalent(record.Values, r.Values));
                if (index < 0) return false;
                remaining.RemoveAt(index);
            }
            return true;
        }
        private static bool Equivalent(object left, object right)
        {
            if (left == null || right == null) return left == right;
            var ld = left as Dictionary<string, object>;
            var rd = right as Dictionary<string, object>;
            if (ld != null || rd != null) return ld != null && rd != null && ld.Count == rd.Count && ld.All(p => rd.ContainsKey(p.Key) && Equivalent(p.Value, rd[p.Key]));
            var la = left as object[];
            var ra = right as object[];
            if (la != null || ra != null) return la != null && ra != null && la.Length == ra.Length && la.Zip(ra, Equivalent).All(x => x);
            return left.Equals(right);
        }

        private static void WriteAtomic(string path, string json, string expectedHash)
        {
            Paths.NoLinks(path);
            string directory = System.IO.Path.GetDirectoryName(path);
            Directory.CreateDirectory(directory);
            string temporary = System.IO.Path.Combine(directory, ".modules-" + Guid.NewGuid().ToString("N") + ".tmp");
            Paths.NoLinks(temporary);
            FileStream held = null;
            try {
                if (expectedHash != null) {
                    held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                    if (Paths.Hash(held) != expectedHash) throw new IOException("OBS 插件管理器记录已变化，操作已停止。");
                } else if (File.Exists(path)) throw new IOException("OBS 插件管理器记录已变化，操作已停止。");
                byte[] bytes = Utf8.GetBytes(json);
                using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { output.Write(bytes, 0, bytes.Length); output.Flush(true); }
                Paths.NoLinks(path);
                if (expectedHash != null) {
                    if (Paths.Hash(path) != expectedHash) throw new IOException("OBS 插件管理器记录已被替换，操作已停止。");
                    File.Replace(temporary, path, null);
                } else File.Move(temporary, path);
            } finally {
                if (held != null) held.Dispose();
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
    }
}
