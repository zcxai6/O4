using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace PCL.Neo.Services;

public sealed record ModpackInfo(string Format, string Name, string Version, string McVersion, int FileCount);

/// <summary>导入结果：写入的文件数、需要单独安装的加载器、以及提示信息。</summary>
public sealed record ModpackImportResult(bool Ok, string Message, int Written, IReadOnlyList<string> Loaders);

/// <summary>
/// 整合包导入导出。对照 HMCL 的 modpack/ 与 PCL.Mac 的 ModrinthModpackIndex：
/// 支持 Modrinth .mrpack、MultiMC mmc-pack.json、MCBBS mcbbs.packmeta 三种格式。
/// 导入只写实例自己的 GameDir（overrides / minecraft），依赖文件按 index 逐项下载。
/// </summary>
public static class ModpackService
{
    public static ModpackInfo Inspect(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("整合包不存在", path);
        using var zip = ZipFile.OpenRead(path);
        var names = zip.Entries.Select(e => e.FullName.Replace('\\', '/')).ToHashSet();
        if (names.Contains("modrinth.index.json"))
        {
            var doc = ReadJson(zip.GetEntry("modrinth.index.json")!);
            var root = doc.RootElement;
            return new ModpackInfo("Modrinth", Str(root, "name"), Str(root, "versionId"),
                root.TryGetProperty("dependencies", out var d) ? Str(d, "minecraft") : "",
                root.TryGetProperty("files", out var f) ? f.GetArrayLength() : 0);
        }
        if (names.Contains("mmc-pack.json"))
        {
            var doc = ReadJson(zip.GetEntry("mmc-pack.json")!);
            var comps = doc.RootElement.GetProperty("components");
            var mc = comps.EnumerateArray().FirstOrDefault(c => Str(c, "uid") == "net.minecraft");
            return new ModpackInfo("MultiMC", Path.GetFileNameWithoutExtension(path), "",
                mc.ValueKind == JsonValueKind.Object ? Str(mc, "version") : "",
                zip.Entries.Count(e => e.FullName.StartsWith("minecraft/", StringComparison.OrdinalIgnoreCase)));
        }
        if (names.Contains("mcbbs.packmeta"))
        {
            var doc = ReadJson(zip.GetEntry("mcbbs.packmeta")!);
            return new ModpackInfo("MCBBS", Str(doc.RootElement, "name"), Str(doc.RootElement, "version"),
                "", zip.Entries.Count(e => e.FullName.StartsWith("overrides/", StringComparison.OrdinalIgnoreCase)));
        }
        return new ModpackInfo("未知", Path.GetFileNameWithoutExtension(path), "", "", 0);
    }

    /// <summary>把整合包内容导进实例目录；返回需要后续安装的加载器列表。</summary>
    public static async Task<ModpackImportResult> ImportAsync(string path, GameInstance instance,
        Action<string>? onStatus = null, CancellationToken ct = default)
    {
        var info = Inspect(path);
        if (info.Format == "未知") return new ModpackImportResult(false, "无法识别的整合包格式", 0, []);
        var gameDir = instance.GameDir;
        Directory.CreateDirectory(gameDir);
        var written = 0;
        var loaders = new List<string>();
        using var zip = ZipFile.OpenRead(path);

        if (info.Format == "Modrinth")
        {
            var doc = ReadJson(zip.GetEntry("modrinth.index.json")!);
            var root = doc.RootElement;
            foreach (var dep in root.TryGetProperty("dependencies", out var d)
                         ? d.EnumerateObject() : Enumerable.Empty<JsonProperty>())
                if (dep.Name is "forge" or "neoforge" or "fabric-loader" or "quilt-loader")
                    loaders.Add($"{dep.Name} {dep.Value}");

            foreach (var e in root.GetProperty("files").EnumerateArray())
            {
                ct.ThrowIfCancellationRequested();
                var rel = Str(e, "path").Replace('\\', '/');
                if (rel.Contains("..") || Path.IsPathRooted(rel)) continue;
                var dest = Path.Combine(gameDir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                var env = e.TryGetProperty("env", out var en) ? en : default;
                if (env.ValueKind == JsonValueKind.Object &&
                    env.TryGetProperty("client", out var cl) && cl.GetString() == "unsupported") continue;
                var urls = e.TryGetProperty("downloads", out var dl) && dl.ValueKind == JsonValueKind.Array
                    ? dl.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToArray() : [];
                if (urls.Length == 0) continue;
                onStatus?.Invoke($"下载 {Path.GetFileName(rel)}…");
                try
                {
                    await RemoteApis.DownloadFileAsync(urls[0], dest, null, ct);
                    written++;
                }
                catch (Exception ex) { onStatus?.Invoke($"跳过 {rel}：{ex.Message}"); }
            }
            ExtractPrefix(zip, "overrides/", gameDir, ref written);
            ExtractPrefix(zip, "client-overrides/", gameDir, ref written);
        }
        else if (info.Format == "MultiMC")
        {
            ExtractPrefix(zip, "minecraft/", gameDir, ref written);
            var doc = ReadJson(zip.GetEntry("mmc-pack.json")!);
            if (doc.RootElement.TryGetProperty("components", out var comps))
                foreach (var c in comps.EnumerateArray())
                {
                    var uid = Str(c, "uid");
                    if (uid is "net.fabricmc.fabric-loader" or "net.minecraftforge" or "org.quiltmc.quilt-loader")
                        loaders.Add($"{uid} {Str(c, "version")}");
                }
        }
        else
        {
            ExtractPrefix(zip, "overrides/", gameDir, ref written);
            if (zip.GetEntry("mcbbs.packmeta") is { } meta)
            {
                var doc = ReadJson(meta);
                if (doc.RootElement.TryGetProperty("addons", out var addons))
                    foreach (var a in addons.EnumerateArray())
                        if (Str(a, "id") is "forge" or "fabric")
                            loaders.Add($"{Str(a, "id")} {Str(a, "version")}");
            }
        }

        return new ModpackImportResult(true,
            $"已导入 {info.Format}「{info.Name}」，写入 {written} 个文件" +
            (loaders.Count > 0 ? $"；还需安装：{string.Join("、", loaders)}" : ""),
            written, loaders);
    }

    /// <summary>把实例自己的目录导出成整合包 zip（跳过缓存与体积大的临时文件）。</summary>
    public static string Export(GameInstance instance, string destPath)
    {
        if (File.Exists(destPath)) File.Delete(destPath);
        using var zip = ZipFile.Open(destPath, ZipArchiveMode.Create);
        foreach (var dir in new[] { "mods", "config", "resourcepacks", "shaderpacks", "saves", "options.txt", "servers.dat" })
        {
            var full = Path.Combine(instance.GameDir, dir);
            if (File.Exists(full))
                zip.CreateEntryFromFile(full, dir);
            else if (Directory.Exists(full))
                foreach (var f in Directory.EnumerateFiles(full, "*", SearchOption.AllDirectories))
                {
                    if (new FileInfo(f).Length > 100L * 1024 * 1024) continue;
                    zip.CreateEntryFromFile(f, Path.GetRelativePath(instance.GameDir, f).Replace('\\', '/'));
                }
        }
        return destPath;
    }

    private static void ExtractPrefix(ZipArchive zip, string prefix, string gameDir, ref int written)
    {
        foreach (var e in zip.Entries)
        {
            var name = e.FullName.Replace('\\', '/');
            if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || name.EndsWith('/')) continue;
            var rel = name[prefix.Length..];
            if (rel.Contains("..") || Path.IsPathRooted(rel)) continue;
            var dest = Path.Combine(gameDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            e.ExtractToFile(dest, true);
            written++;
        }
    }

    private static JsonDocument ReadJson(ZipArchiveEntry entry)
    {
        using var s = entry.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return JsonDocument.Parse(ms.ToArray());
    }

    private static string Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? "" : "";
}
