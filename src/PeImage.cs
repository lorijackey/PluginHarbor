using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ObsPluginManager
{
    // Inspect PE exports as data. Never LoadLibrary a third-party DLL.
    public static class PeImage
    {
        public static bool IsObsModule(string path)
        {
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var r = new BinaryReader(stream))
                {
                    if (stream.Length < 64 || r.ReadUInt16() != 0x5a4d) return false;
                    stream.Position = 0x3c;
                    long pe = r.ReadUInt32();
                    if (pe > stream.Length - 24) return false;
                    stream.Position = pe;
                    if (r.ReadUInt32() != 0x00004550) return false;
                    r.ReadUInt16();
                    int sections = r.ReadUInt16();
                    if (sections < 1 || sections > 96) return false;
                    stream.Position = pe + 20;
                    int optionalSize = r.ReadUInt16();
                    if ((r.ReadUInt16() & 0x2000) == 0) return false;
                    long optional = pe + 24;
                    ushort magic = r.ReadUInt16();
                    int offset = magic == 0x20b ? 112 : magic == 0x10b ? 96 : -1;
                    if (offset < 0 || optionalSize < offset + 8) return false;
                    stream.Position = optional + offset;
                    uint exportRva = r.ReadUInt32();
                    if (exportRva == 0) return false;
                    var table = new List<uint[]>();
                    stream.Position = optional + optionalSize;
                    for (int i = 0; i < sections; i++)
                    {
                        r.ReadBytes(8); uint virtualSize = r.ReadUInt32(); uint va = r.ReadUInt32();
                        uint rawSize = r.ReadUInt32(); uint raw = r.ReadUInt32(); r.ReadBytes(16);
                        table.Add(new uint[] { va, rawSize, raw, virtualSize });
                    }
                    Func<uint, long> locate = delegate(uint address) {
                        foreach (var s in table)
                            if (address >= s[0] && (ulong)address - s[0] < s[1]) {
                                long pos = (long)s[2] + address - s[0];
                                if (pos >= stream.Length) break;
                                return pos;
                            }
                        throw new InvalidDataException("Invalid PE RVA");
                    };
                    stream.Position = locate(exportRva) + 24;
                    uint count = r.ReadUInt32(); r.ReadUInt32(); uint namesRva = r.ReadUInt32();
                    if (count > 65536) return false;
                    long names = locate(namesRva);
                    var found = new HashSet<string>(StringComparer.Ordinal);
                    for (uint i = 0; i < count; i++)
                    {
                        stream.Position = names + i * 4;
                        uint address = r.ReadUInt32(); stream.Position = locate(address);
                        var bytes = new List<byte>();
                        for (int j = 0; j < 256; j++) { byte b = r.ReadByte(); if (b == 0) break; bytes.Add(b); }
                        found.Add(Encoding.ASCII.GetString(bytes.ToArray()));
                    }
                    return found.Contains("obs_module_load") && found.Contains("obs_module_ver") && found.Contains("obs_module_set_pointer");
                }
            }
            catch (EndOfStreamException) { return false; }
            catch (InvalidDataException) { return false; }
            catch (ArgumentException) { return false; }
        }
    }
}
