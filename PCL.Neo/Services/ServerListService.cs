using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace PCL.Neo.Services;

public sealed record ServerEntry(string Name, string Ip, bool AcceptTextures = true);

/// <summary>
/// servers.dat 读写（NBT 格式）。对照 HMCL 的 ServersDatFile：
/// 根 Compound → TAG_List("servers") → 每项 Compound 含 name/ip/icon/acceptTextures。
/// 只实现这个文件用到的 TAG 类型，保持无第三方依赖。
/// </summary>
public static class ServerListService
{
    public static string FilePath(GameInstance instance) => Path.Combine(instance.GameDir, "servers.dat");

    public static IReadOnlyList<ServerEntry> Load(GameInstance instance)
    {
        var path = FilePath(instance);
        if (!File.Exists(path)) return [];
        try
        {
            using var fs = File.OpenRead(path);
            // servers.dat 可能是 gzip 压缩的（旧版/部分启动器）
            if (fs.Length > 2)
            {
                var b0 = fs.ReadByte(); var b1 = fs.ReadByte(); fs.Position = 0;
                if (b0 == 0x1F && b1 == 0x8B)
                {
                    using var gz = new GZipStream(fs, CompressionMode.Decompress);
                    using var mem = new MemoryStream();
                    gz.CopyTo(mem);
                    return Parse(mem.ToArray());
                }
            }
            using var ms = new MemoryStream();
            fs.CopyTo(ms);
            return Parse(ms.ToArray());
        }
        catch { return []; }
    }

    public static void Save(GameInstance instance, IReadOnlyList<ServerEntry> servers)
    {
        var path = FilePath(instance);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var ms = new MemoryStream();
        using (var w = new NbtWriter(ms))
        {
            w.WriteByte(0x0A); w.WriteString("");           // 根 Compound
            w.WriteByte(0x09); w.WriteString("servers");      // TAG_List
            w.WriteByte(0x0A);                                // 元素类型 Compound
            w.WriteInt(servers.Count);
            foreach (var s in servers)
            {
                w.WriteByte(0x08); w.WriteString("name"); w.WriteString(s.Name);
                w.WriteByte(0x08); w.WriteString("ip"); w.WriteString(s.Ip);
                w.WriteByte(0x08); w.WriteString("icon"); w.WriteString("");
                w.WriteByte(0x01); w.WriteString("acceptTextures"); w.WriteByte((byte)(s.AcceptTextures ? 1 : 0));
                w.WriteByte(0x00);
            }
            w.WriteByte(0x00);
        }
        File.WriteAllBytes(path, ms.ToArray());
    }

    public static IReadOnlyList<ServerEntry> Add(GameInstance instance, ServerEntry entry)
    {
        var list = Load(instance).ToList();
        var i = list.FindIndex(s => string.Equals(s.Ip, entry.Ip, StringComparison.OrdinalIgnoreCase));
        if (i >= 0) list[i] = entry; else list.Add(entry);
        Save(instance, list);
        return list;
    }

    public static IReadOnlyList<ServerEntry> Remove(GameInstance instance, string ip)
    {
        var list = Load(instance).Where(s => !string.Equals(s.Ip, ip, StringComparison.OrdinalIgnoreCase)).ToList();
        Save(instance, list);
        return list;
    }

    private static IReadOnlyList<ServerEntry> Parse(byte[] data)
    {
        var r = new NbtReader(data);
        if (r.ReadByte() != 0x0A) return [];
        r.ReadString();
        while (true)
        {
            var type = r.ReadByte();
            if (type == 0x00) break;
            var name = r.ReadString();
            if (type == 0x09 && name == "servers")
            {
                var elem = r.ReadByte();
                var count = r.ReadInt();
                if (elem != 0x0A || count < 0 || count > 10000) return [];
                var result = new List<ServerEntry>();
                for (var i = 0; i < count; i++) result.Add(ReadServerCompound(r));
                return result;
            }
            Skip(r, type);
        }
        return [];
    }

    private static ServerEntry ReadServerCompound(NbtReader r)
    {
        string name = "", ip = ""; var accept = true;
        while (true)
        {
            var type = r.ReadByte();
            if (type == 0x00) break;
            var key = r.ReadString();
            switch (type)
            {
                case 0x08:
                    var v = r.ReadString();
                    if (key == "name") name = v;
                    else if (key == "ip") ip = v;
                    break;
                case 0x01: if (key == "acceptTextures") accept = r.ReadByte() != 0; else r.ReadByte(); break;
                default: Skip(r, type); break;
            }
        }
        return new ServerEntry(name, ip, accept);
    }

    private static void Skip(NbtReader r, byte type)
    {
        switch (type)
        {
            case 0x01: r.ReadByte(); break;
            case 0x02: r.ReadInt16(); break;
            case 0x03: r.ReadInt(); break;
            case 0x04: r.Skip(8); break;
            case 0x05: r.Skip(4); break;
            case 0x06: r.Skip(8); break;
            case 0x08: r.ReadString(); break;
            case 0x0A:
                while (true)
                {
                    var t = r.ReadByte();
                    if (t == 0x00) break;
                    r.ReadString(); Skip(r, t);
                }
                break;
            default: throw new InvalidDataException($"不支持的 NBT TAG: {type}");
        }
    }

    private sealed class NbtReader(byte[] data)
    {
        private int _p;
        private byte[] D => data;
        public byte ReadByte() { Need(1); return D[_p++]; }
        public int ReadInt16() { Need(2); var v = (D[_p] << 8) | D[_p + 1]; _p += 2; return v; }
        public int ReadInt() { Need(4); var v = (D[_p] << 24) | (D[_p + 1] << 16) | (D[_p + 2] << 8) | D[_p + 3]; _p += 4; return v; }
        public string ReadString()
        {
            var len = ReadInt16();
            if (len < 0) throw new InvalidDataException("NBT 字符串长度为负");
            Need(len);
            var s = Encoding.UTF8.GetString(D, _p, len); _p += len; return s;
        }
        public void Skip(int n) { Need(n); _p += n; }
        private void Need(int n) { if (_p + n > D.Length) throw new EndOfStreamException("servers.dat 数据不完整"); }
    }

    private sealed class NbtWriter(Stream s) : IDisposable
    {
        public void WriteByte(byte b) => s.WriteByte(b);
        public void WriteInt(int v)
        {
            s.WriteByte((byte)(v >> 24)); s.WriteByte((byte)(v >> 16));
            s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v);
        }
        public void WriteString(string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            if (bytes.Length > short.MaxValue) throw new InvalidDataException("NBT 字符串过长");
            s.WriteByte((byte)(bytes.Length >> 8)); s.WriteByte((byte)bytes.Length);
            s.Write(bytes, 0, bytes.Length);
        }
        public void Dispose() => s.Flush();
    }
}
