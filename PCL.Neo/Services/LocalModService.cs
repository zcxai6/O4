using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;

namespace PCL.Neo.Services;

/// <summary>本地 mods 目录里的一个 jar（含被禁用的 .jar.disabled）。</summary>
public sealed record LocalModItem(
    string FileName, string FullPath, string Name, string Version,
    string Description, string ModId, long Size, bool IsEnabled)
{
    public string SizeText => Size >= 1048576 ? $"{Size / 1048576.0:F1} MB" : $"{Size / 1024.0:F0} KB";

    public string StateText => IsEnabled ? "已启用" : "已禁用";

    public string VersionText => string.IsNullOrWhiteSpace(Version) ? "版本未知" : Version;
}

/// <summary>
/// 8.2.5：本地 Mod 扫描与管理。
/// 与 Core 里的 ModInfoReader 不同，这里**专为 UI 列表设计**：
/// · 一个坏 jar / 没有元数据 / TOML 解析失败都不能让整页崩；
/// · 禁用的 .jar.disabled 也要扫出来（Core 只读 *.jar）；
/// · 不改磁盘图标缓存目录，只读元数据，不做写操作。
/// </summary>
public static class LocalModService
{
    private const string DisabledSuffix = ".disabled";

    public static string ModsDirectory(string gameRoot) => Path.Combine(gameRoot, "mods");

    public static IReadOnlyList<LocalModItem> Scan(string gameRoot) =>
        ScanFolder(ModsDirectory(gameRoot));

    /// <summary>
    /// 直接按 mods 目录扫描。多实例 / 版本隔离布局下 mods 不在共享 gameRoot，
    /// 调用方应先用 GameDirectoryResolver 解析出当前实例的 ModsDir。
    /// </summary>
    public static IReadOnlyList<LocalModItem> ScanFolder(string dir)
    {
        var result = new List<LocalModItem>();
        if (!Directory.Exists(dir)) return result;

        var files = Directory.EnumerateFiles(dir)
            .Where(f => f.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) ||
                        f.EndsWith(".jar" + DisabledSuffix, StringComparison.OrdinalIgnoreCase));

        foreach (var path in files)
        {
            var enabled = !path.EndsWith(DisabledSuffix, StringComparison.OrdinalIgnoreCase);
            var fileName = Path.GetFileName(path);
            string name = Path.GetFileNameWithoutExtension(enabled ? fileName : fileName[..^DisabledSuffix.Length]);
            var version = "";
            var description = "";
            var modId = "";

            try
            {
                var info = ReadMetadata(path);
                if (!string.IsNullOrWhiteSpace(info.Name)) name = info.Name;
                version = info.Version;
                description = info.Description;
                modId = info.ModId;
            }
            catch
            {
                // 单个 jar 读不出来不影响列表其它项
            }

            long size;
            try { size = new FileInfo(path).Length; }
            catch { size = 0; }

            result.Add(new LocalModItem(fileName, path, name, version, description, modId, size, enabled));
        }

        return result.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static (string Name, string Version, string Description, string ModId) ReadMetadata(string path)
    {
        using var zip = ZipFile.OpenRead(path);

        // Fabric / Quilt：fabric.mod.json
        var fabric = zip.GetEntry("fabric.mod.json");
        if (fabric is not null)
        {
            using var s = new StreamReader(fabric.Open());
            using var doc = JsonDocument.Parse(s.ReadToEnd());
            var root = doc.RootElement;
            return (
                Text(root, "name"),
                Text(root, "version"),
                Text(root, "description"),
                Text(root, "id"));
        }

        // Forge 1.13+：META-INF/mods.toml（只取几个简单键，不引 TOML 解析器）
        var toml = zip.GetEntry("META-INF/mods.toml");
        if (toml is not null)
        {
            using var s = new StreamReader(toml.Open());
            var text = s.ReadToEnd();
            return (
                TomlValue(text, "displayName"),
                TomlValue(text, "version"),
                TomlValue(text, "description"),
                TomlValue(text, "modId"));
        }

        // 老 Forge：mcmod.info
        var legacy = zip.GetEntry("mcmod.info");
        if (legacy is not null)
        {
            using var s = new StreamReader(legacy.Open());
            using var doc = JsonDocument.Parse(s.ReadToEnd());
            var root = doc.RootElement;
            var first = root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0
                ? root[0]
                : root.TryGetProperty("modList", out var ml) && ml.ValueKind == JsonValueKind.Array &&
                  ml.GetArrayLength() > 0
                    ? ml[0]
                    : root;
            return (Text(first, "name"), Text(first, "version"), Text(first, "description"), Text(first, "modid"));
        }

        return ("", "", "", "");
    }

    private static string Text(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object &&
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? ""
            : "";

    private static string TomlValue(string text, string key)
    {
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith(key + "=", StringComparison.Ordinal)) continue;
            var value = line[(key.Length + 1)..].Trim().Trim('"', '\'');
            // 形如 "${file.jarVersion}" 的占位符对 UI 没意义
            return value.StartsWith("${") ? "" : value;
        }

        return "";
    }

    /// <summary>启用 / 禁用：改后缀而不是删文件，随时可还原。</summary>
    public static string SetEnabled(LocalModItem mod, bool enabled)
    {
        if (mod.IsEnabled == enabled) return mod.FullPath;

        var dest = enabled
            ? mod.FullPath[..^DisabledSuffix.Length]
            : mod.FullPath + DisabledSuffix;
        if (File.Exists(dest))
            throw new InvalidOperationException($"目标文件已存在，避免覆盖：{Path.GetFileName(dest)}");

        File.Move(mod.FullPath, dest);
        return dest;
    }

    public static void Delete(LocalModItem mod)
    {
        if (File.Exists(mod.FullPath)) File.Delete(mod.FullPath);
    }
}
