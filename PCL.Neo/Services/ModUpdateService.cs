using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace PCL.Neo.Services;

public sealed record ModUpdateItem(string Name, string OldFile, string Version, string DownloadUrl, string NewFile);

/// <summary>
/// 模组批量更新。对照 PCL.Mac 的 ModUpdateService：按 sha1 向 Modrinth 的
/// version_files 接口查询本地 jar，再按游戏版本/加载器找兼容的新版本；
/// 替换前把旧文件备份到 mods/.o4-backup，支持一键撤回。
/// </summary>
public sealed class ModUpdateService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private const string BackupDirName = ".o4-backup";

    public static string BackupDir(string gameDir) => Path.Combine(gameDir, "mods", BackupDirName);

    /// <summary>检查可更新的模组（只读，不写文件）。</summary>
    public static async Task<IReadOnlyList<ModUpdateItem>> CheckAsync(string gameDir,
        string? gameVersion, string? loader, Action<string>? onStatus = null, CancellationToken ct = default)
    {
        var mods = LocalModService.ScanFolder(Path.Combine(gameDir, "mods"))
            .Where(m => m.IsEnabled && File.Exists(m.FullPath)).ToList();
        if (mods.Count == 0) return [];
        var hashes = mods.Select(m => Sha1(m.FullPath)).Where(h => h.Length > 0).ToArray();
        if (hashes.Length == 0) return [];

        onStatus?.Invoke($"正在查询 {hashes.Length} 个模组的版本信息…");
        var map = await QueryVersionsAsync(hashes, ct);
        var byHash = mods.Where(m => Sha1(m.FullPath) is var h && map.ContainsKey(h))
            .ToDictionary(m => Sha1(m.FullPath), m => m);
        var result = new List<ModUpdateItem>();
        foreach (var (hash, ver) in map)
        {
            ct.ThrowIfCancellationRequested();
            var mod = byHash.GetValueOrDefault(hash);
            if (mod is null) continue;
            var projectId = Str(ver, "project_id");
            var currentVersionId = Str(ver, "id");
            if (string.IsNullOrEmpty(projectId)) continue;
            try
            {
                var versions = await RemoteApis.ModrinthVersionsAsync(projectId, gameVersion, loader, ct);
                var latest = versions.FirstOrDefault(v => v.Id != currentVersionId);
                var file = latest?.Files.FirstOrDefault(f => f.Url.Length > 0)
                           ?? latest?.Files.FirstOrDefault();
                if (latest is null || file is null) continue;
                result.Add(new ModUpdateItem(mod.Name, mod.FullPath, latest.Id, file.Url, file.FileName));
            }
            catch { /* 单个模组查询失败不影响整批 */ }
        }
        return result;
    }

    /// <summary>批量替换；返回成功数。旧文件全部进 .o4-backup 以便撤回。</summary>
    public static async Task<int> ApplyAsync(IReadOnlyList<ModUpdateItem> items,
        Action<string>? onStatus = null, CancellationToken ct = default)
    {
        if (items.Count == 0) return 0;
        // OldFile 形如 <gameDir>/mods/xxx.jar，备份目录就是同级 mods/.o4-backup
        var backup = Path.Combine(Path.GetDirectoryName(items[0].OldFile)!, BackupDirName);
        Directory.CreateDirectory(backup);
        var done = 0;
        foreach (var item in items)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                File.Copy(item.OldFile, Path.Combine(backup, Path.GetFileName(item.OldFile)), true);
                var dest = Path.Combine(Path.GetDirectoryName(item.OldFile)!, item.NewFile);
                onStatus?.Invoke($"更新 {item.Name}…");
                await RemoteApis.DownloadFileAsync(item.DownloadUrl, dest, null, ct);
                if (!string.Equals(dest, item.OldFile, StringComparison.OrdinalIgnoreCase))
                    File.Delete(item.OldFile);
                done++;
            }
            catch (Exception ex) { onStatus?.Invoke($"{item.Name} 更新失败：{ex.Message}"); }
        }
        return done;
    }

    /// <summary>撤回：把备份里的最新一批还原（按备份时间倒序的文件）。</summary>
    public static int Undo(string gameDir)
    {
        var backup = BackupDir(gameDir);
        if (!Directory.Exists(backup)) return 0;
        var mods = Path.Combine(gameDir, "mods");
        var n = 0;
        foreach (var f in Directory.EnumerateFiles(backup, "*.jar*"))
        {
            try
            {
                var name = Path.GetFileName(f);
                var current = Directory.EnumerateFiles(mods, "*.jar")
                    .Where(x => !string.Equals(x, Path.Combine(mods, name), StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
                if (current is not null) File.Delete(current);
                File.Copy(f, Path.Combine(mods, name), true);
                n++;
            }
            catch { /* 单个还原失败继续 */ }
        }
        return n;
    }

    private static async Task<Dictionary<string, JsonElement>> QueryVersionsAsync(
        IReadOnlyList<string> hashes, CancellationToken ct)
    {
        try
        {
            var body = JsonSerializer.Serialize(new { hashes, algorithm = "sha1" });
            using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.modrinth.com/v2/version_files")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
            using var resp = await Http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) return [];
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            return doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());
        }
        catch { return []; }
    }

    private static string Sha1(string path)
    {
        try { return Convert.ToHexString(SHA1.HashData(File.ReadAllBytes(path))).ToLowerInvariant(); }
        catch { return ""; }
    }

    private static string Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? "" : "";
}
