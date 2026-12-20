using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PCL.Neo.Services;

/// <summary>游戏目录的整体布局。</summary>
public enum GameDirectoryLayout
{
    /// <summary>官方 / 国内启动器：&lt;root&gt;/versions/&lt;实例&gt;/&lt;实例&gt;.json</summary>
    Official,

    /// <summary>国外多实例启动器：&lt;root&gt;/&lt;实例&gt;/.minecraft + mmc-pack.json / instance.cfg</summary>
    MultiInstance,

    /// <summary>同一个根目录下两种布局混着放（用户实测场景）。</summary>
    Mixed,

    /// <summary>目录存在但没识别到实例。</summary>
    Empty,

    /// <summary>目录不存在。</summary>
    Missing
}

/// <summary>
/// 一个可启动实例。Root 永远是共享缓存层（versions / libraries / assets 都在那里），
/// GameDir 才是 JVM 的 --gameDir（该实例自己的 mods / saves / config）。
/// 启动只切 --gameDir，classpath / assets / natives 一律从 Root 拼。
/// </summary>
public sealed record GameInstance(
    string Id,
    string Root,
    string GameDir,
    string ModsDir,
    string VersionJson,
    string LayoutLabel,
    bool Ready,
    string DeleteTarget,
    string Kind = "原版")
{
    public string SavesDir => Path.Combine(GameDir, "saves");
}

/// <summary>一次目录解析的结果，供首页 / 版本管理 / 本地 Mod / 设置页共用。</summary>
public sealed record GameDirectorySnapshot(
    string ConfiguredPath,
    string SharedRoot,
    GameDirectoryLayout Layout,
    string Description,
    IReadOnlyList<GameInstance> Instances)
{
    public string VersionsDir => Path.Combine(SharedRoot, "versions");

    public GameInstance? Find(string? id) => string.IsNullOrWhiteSpace(id)
        ? null
        : Instances.FirstOrDefault(i => string.Equals(i.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>按当前选中实例取 mods 目录；找不到就退回共享 .minecraft/mods。</summary>
    public string ModsDirectoryFor(string? id) =>
        Find(id)?.ModsDir ?? Path.Combine(SharedRoot, "mods");
}

/// <summary>
/// 游戏目录布局识别。Minecraft 生态里长期并存两套放置方式，用户还可能把它们混在同一个文件夹：
///
/// · 官方 / 国内（PCL2、HMCL、官方启动器）：
///      .minecraft/versions/&lt;实例&gt;/&lt;实例&gt;.json + .jar
///   共享 .minecraft/libraries、assets；开启「版本隔离」时实例目录里另有 mods / saves。
///
/// · 国外多实例（Prism Launcher / MultiMC）：
///      &lt;root&gt;/&lt;实例&gt;/mmc-pack.json（或 instance.cfg）
///      &lt;root&gt;/&lt;实例&gt;/.minecraft/{versions,mods,saves,...}
///   每个实例自带 .minecraft，清单文件描述加载器与版本。
///
/// 本类只读文件系统，不联网、不启动进程；扫描结果按实例名去重合并。
/// </summary>
public static class GameDirectoryResolver
{
    private static readonly string[] ManifestNames =
        ["mmc-pack.json", "instance.cfg", "instance.json", "pack.json"];

    // 多实例布局里这些是公共资源目录，不是实例
    private static readonly HashSet<string> NonInstanceDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "versions", "libraries", "assets", "mods", "saves", "resourcepacks",
        "logs", "crash-reports", "cache", "tmp", ".minecraft",
        "natives", "runtime", "download", "schematics", "config"
    };

    private static readonly string[] IsolationMarkers =
        ["mods", "saves", "resourcepacks", "config", "options.txt"];

    public static GameDirectorySnapshot Resolve(string? configuredPath)
    {
        if (string.IsNullOrWhiteSpace(configuredPath))
            return Empty(configuredPath ?? "", GameDirectoryLayout.Missing, "还没有设置游戏目录。");

        string root;
        try
        {
            root = Path.GetFullPath(configuredPath.Trim());
        }
        catch (Exception ex)
        {
            return Empty(configuredPath, GameDirectoryLayout.Missing, $"游戏目录路径无效：{ex.Message}");
        }

        if (!Directory.Exists(root))
            return Empty(root, GameDirectoryLayout.Missing, $"目录不存在：{root}");

        var sharedRoot = ResolveSharedRoot(root);

        var instances = new Dictionary<string, GameInstance>(StringComparer.OrdinalIgnoreCase);
        var official = ScanOfficial(sharedRoot);
        var multi = ScanMultiInstance(root, sharedRoot);

        foreach (var i in official) instances.TryAdd(i.Id, i);
        foreach (var i in multi) instances.TryAdd(i.Id, i);

        var list = instances.Values
            .OrderBy(i => i.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var layout = official.Count > 0 && multi.Count > 0
            ? GameDirectoryLayout.Mixed
            : multi.Count > 0 ? GameDirectoryLayout.MultiInstance
            : official.Count > 0 ? GameDirectoryLayout.Official
            : GameDirectoryLayout.Empty;

        var description = layout switch
        {
            GameDirectoryLayout.Mixed =>
                $"混合布局：官方 versions/ 与多实例清单都在，已合并 {list.Count} 个实例（官方 {official.Count} / 多实例 {multi.Count}）。",
            GameDirectoryLayout.Official =>
                $"官方 / 国内布局（.minecraft/versions/实例），识别到 {list.Count} 个实例。",
            GameDirectoryLayout.MultiInstance =>
                $"多实例布局（实例/.minecraft + 清单文件），识别到 {list.Count} 个实例。",
            GameDirectoryLayout.Empty =>
                "没有识别到实例。支持两种写法：.minecraft/versions/实例/，或 实例/.minecraft + mmc-pack.json（instance.cfg）；两种混着放也行。",
            _ => "目录不可用。"
        };

        return new GameDirectorySnapshot(root, sharedRoot, layout, description, list);
    }

    private static GameDirectorySnapshot Empty(string path, GameDirectoryLayout layout, string text) =>
        new(path, path, layout, text, Array.Empty<GameInstance>());

    /// <summary>
    /// 共享缓存层（launcherRoot）：versions / libraries / assets / instances 都在这一层，不随实例走。
    /// 用户可能选 .minecraft 本身，也可能选 instances/&lt;实例&gt;，后一种要向上找回 launcherRoot。
    /// </summary>
    private static string ResolveSharedRoot(string root)
    {
        if (Directory.Exists(Path.Combine(root, "versions")) ||
            Directory.Exists(Path.Combine(root, "libraries")) ||
            Directory.Exists(Path.Combine(root, "instances")))
            return root;

        // launcherRoot/instances/<实例>：实例自己带的 .minecraft 不是共享层，要向上找回 launcherRoot
        var parent = Path.GetDirectoryName(root);
        if (!string.IsNullOrEmpty(parent) &&
            string.Equals(Path.GetFileName(parent), "instances", StringComparison.OrdinalIgnoreCase))
        {
            var launcher = Path.GetDirectoryName(parent);
            if (!string.IsNullOrEmpty(launcher)) return launcher;
        }

        // 普通「实例根目录」：下面还有一层 .minecraft
        var inner = Path.Combine(root, ".minecraft");
        if (Directory.Exists(inner)) return inner;

        return root;
    }

    /// <summary>官方布局：扫描 &lt;root&gt;/versions/*，兼容版本隔离。</summary>
    private static List<GameInstance> ScanOfficial(string root)
    {
        var result = new List<GameInstance>();
        var versions = Path.Combine(root, "versions");
        if (!Directory.Exists(versions)) return result;

        foreach (var dir in SafeDirectories(versions))
        {
            var name = Path.GetFileName(dir);
            if (string.IsNullOrWhiteSpace(name)) continue;

            var jsonPath = Path.Combine(dir, name + ".json");
            if (!File.Exists(jsonPath))
            {
                // 有些加载器把 json 命名成别的（如 forge-xxx.json），取目录里第一个
                var first = SafeFiles(dir, "*.json").FirstOrDefault();
                if (first is null) continue;
                jsonPath = first;
            }

            var id = ReadVersionId(jsonPath) ?? name;
            var inherits = HasInheritsFrom(jsonPath);
            var jarPath = Path.Combine(dir, id + ".jar");
            if (!File.Exists(jarPath)) jarPath = Path.Combine(dir, name + ".jar");
            var ready = File.Exists(jsonPath) && (File.Exists(jarPath) || inherits);

            // 版本隔离：实例目录自带 mods / saves 时，--gameDir 必须指向实例目录
            var isolated = IsolationMarkers.Any(m =>
                Directory.Exists(Path.Combine(dir, m)) || File.Exists(Path.Combine(dir, m)));
            var gameDir = isolated ? dir : root;

            result.Add(new GameInstance(
                id, root, gameDir, Path.Combine(gameDir, "mods"), jsonPath,
                isolated ? "官方 · 版本隔离" : "官方 · 共享", ready, dir,
                DetectLoader(jsonPath, null, id)));
        }

        return result;
    }

    /// <summary>
    /// 多实例布局：一级子目录里带清单文件（mmc-pack.json / instance.cfg）或自带 .minecraft 的算实例。
    /// 同时也认「实例目录/versions/」这种不带清单、但内层是完整 .minecraft 的写法。
    /// </summary>
    private static List<GameInstance> ScanMultiInstance(string root, string sharedRoot)
    {
        var result = new List<GameInstance>();

        var scanRoots = new List<string> { sharedRoot };
        if (!string.Equals(root, sharedRoot, StringComparison.OrdinalIgnoreCase))
            scanRoots.Add(root);

        var candidates = new List<string>();
        foreach (var scanRoot in scanRoots)
        {
            candidates.AddRange(SafeDirectories(scanRoot));
            var instancesDir = Path.Combine(scanRoot, "instances");
            if (Directory.Exists(instancesDir))
                candidates.AddRange(SafeDirectories(instancesDir));
        }

        foreach (var dir in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(dir);
            if (string.IsNullOrWhiteSpace(name) || NonInstanceDirs.Contains(name)) continue;
            if (string.Equals(dir, sharedRoot, StringComparison.OrdinalIgnoreCase)) continue;

            var innerMc = Path.Combine(dir, ".minecraft");
            var hasInner = Directory.Exists(innerMc);
            var manifest = ManifestNames.Select(m => Path.Combine(dir, m)).FirstOrDefault(File.Exists);
            var innerVersions = hasInner ? Path.Combine(innerMc, "versions") : Path.Combine(dir, "versions");
            var hasInnerVersions = Directory.Exists(innerVersions);

            // 三个信号至少有一个，避免把普通文件夹误判成实例
            if (manifest is null && !hasInner && !hasInnerVersions) continue;

            var gameDir = hasInner ? innerMc : dir;
            var id = ReadInstanceName(manifest) ?? name;

            // 版本清单可能只在共享层，实例内层只放 mods / saves
            var jsonPath = FindVersionJson(gameDir) ?? FindVersionJson(sharedRoot);
            var ready = manifest is not null || hasInner || jsonPath is not null;

            result.Add(new GameInstance(
                id, sharedRoot, gameDir, Path.Combine(gameDir, "mods"), jsonPath ?? "",
                manifest is not null ? "实例模式 · 清单" : "实例模式 · 独立 .minecraft", ready, dir,
                DetectLoader(jsonPath, manifest, id)));
        }

        return result;
    }

    /// <summary>优先 versions/&lt;x&gt;/&lt;x&gt;.json，其次 MultiMC 的 patches/*.json。</summary>
    private static string? FindVersionJson(string mcDir)
    {
        var versions = Path.Combine(mcDir, "versions");
        if (Directory.Exists(versions))
        {
            foreach (var d in SafeDirectories(versions))
            {
                var candidate = Path.Combine(d, Path.GetFileName(d) + ".json");
                if (File.Exists(candidate)) return candidate;
            }
            var any = SafeFiles(versions, "*.json").FirstOrDefault();
            if (any is not null) return any;
        }

        var patches = Path.Combine(mcDir, "patches");
        if (Directory.Exists(patches)) return SafeFiles(patches, "*.json").FirstOrDefault();
        return null;
    }

    /// <summary>
    /// 加载器类型必须从版本清单里读，不能只看实例名：Forge / Fabric 的 json
    /// 里 id 常常还是 "1.20.1"，按名字猜会把模组实例误标成原版。
    /// </summary>
    public static string DetectLoader(string? versionJson, string? manifest, string id)
    {
        var signals = new List<string> { id };

        if (!string.IsNullOrEmpty(versionJson) && File.Exists(versionJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(versionJson));
                var r = doc.RootElement;
                foreach (var key in new[] { "id", "mainClass", "inheritsFrom" })
                    if (r.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String)
                        signals.Add(v.GetString() ?? "");
                if (r.TryGetProperty("libraries", out var libs) && libs.ValueKind == JsonValueKind.Array)
                    foreach (var l in libs.EnumerateArray())
                        if (l.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String)
                            signals.Add(n.GetString() ?? "");
            }
            catch { /* 坏 json 退回按名字判断 */ }
        }

        if (!string.IsNullOrEmpty(manifest) && File.Exists(manifest))
        {
            try
            {
                var raw = File.ReadAllText(manifest);
                signals.Add(raw.Length > 200_000 ? raw[..200_000] : raw);
                if (manifest.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    using var doc = JsonDocument.Parse(raw);
                    if (doc.RootElement.TryGetProperty("components", out var cs) &&
                        cs.ValueKind == JsonValueKind.Array)
                        foreach (var c in cs.EnumerateArray())
                            if (c.TryGetProperty("uid", out var uid) && uid.ValueKind == JsonValueKind.String)
                                signals.Add(uid.GetString() ?? "");
                }
            }
            catch { /* 清单读不到就只用版本 json / 名字 */ }
        }

        var all = string.Join(" ", signals).ToLowerInvariant();
        if (all.Contains("neoforge") || all.Contains("net.neoforged")) return "NeoForge";
        if (all.Contains("legacy-fabric") || all.Contains("legacyfabric")) return "Legacy Fabric";
        if (all.Contains("fabric") || all.Contains("net.fabricmc")) return "Fabric";
        if (all.Contains("quilt") || all.Contains("org.quiltmc")) return "Quilt";
        if (all.Contains("optifine")) return "OptiFine";
        if (all.Contains("forge") || all.Contains("net.minecraftforge") || all.Contains("launchwrapper"))
            return "Forge";
        return "原版";
    }

    private static string? ReadVersionId(string jsonPath)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
            if (doc.RootElement.TryGetProperty("id", out var id) &&
                id.ValueKind == JsonValueKind.String)
            {
                var s = id.GetString();
                if (!string.IsNullOrWhiteSpace(s)) return s;
            }
        }
        catch { /* 坏 json 不影响列表：退回用目录名 */ }
        return null;
    }

    private static bool HasInheritsFrom(string jsonPath)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
            return doc.RootElement.TryGetProperty("inheritsFrom", out var v) &&
                   v.ValueKind == JsonValueKind.String;
        }
        catch { return false; }
    }

    /// <summary>instance.cfg 里的 name= 比文件夹名更贴近用户看到的实例名。</summary>
    private static string? ReadInstanceName(string? manifestPath)
    {
        if (manifestPath is null) return null;
        try
        {
            if (!manifestPath.EndsWith(".cfg", StringComparison.OrdinalIgnoreCase)) return null;
            foreach (var line in File.ReadLines(manifestPath))
            {
                var s = line.Trim();
                if (!s.StartsWith("name=", StringComparison.OrdinalIgnoreCase)) continue;
                var v = s[5..].Trim();
                if (v.Length > 0) return v;
            }
        }
        catch { /* 读不到就用文件夹名 */ }
        return null;
    }

    private static IEnumerable<string> SafeDirectories(string path)
    {
        try { return Directory.EnumerateDirectories(path).ToArray(); }
        catch { return Array.Empty<string>(); }
    }

    private static IEnumerable<string> SafeFiles(string path, string pattern)
    {
        try { return Directory.EnumerateFiles(path, pattern).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray(); }
        catch { return Array.Empty<string>(); }
    }
}
