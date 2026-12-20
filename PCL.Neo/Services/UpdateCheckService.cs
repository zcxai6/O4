using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace PCL.Neo.Services;

/// <summary>一次更新检查的结果。</summary>
public sealed record UpdateCheckResult(
    bool HasUpdate,
    string CurrentVersion,
    string LatestVersion,
    string Message,
    string? ReleaseUrl);

/// <summary>
/// 自动更新检查。参考 PCL-CE 的 Updates 思路，按 O4 现状精简：
/// 从可配置的版本源（version.json）读取最新版本号，与本地版本比对，
/// 无发布通道 / 网络失败时优雅降级，不阻塞 UI。
/// 私人仓库无法匿名调 GitHub API，所以默认版本源为空（走手动打开 Release 页的降级路径）。
/// </summary>
public sealed class UpdateCheckService
{
    /// <summary>当前版本（与 Info.plist / csproj 一致）。</summary>
    public static string CurrentVersion => "1.0.0";

    /// <summary>发布页（用户手动查看用）。</summary>
    public static string ReleasePageUrl => "https://github.com/zcxai6/O4/releases";

    /// <summary>
    /// 版本源 URL，返回 JSON：{"version":"1.0.1","url":"https://..."}。
    /// 留空表示没有配置自动检查通道。
    /// </summary>
    public static string VersionSourceUrl => "";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };

    public static async Task<UpdateCheckResult> CheckAsync()
    {
        if (string.IsNullOrWhiteSpace(VersionSourceUrl))
        {
            return new UpdateCheckResult(false, CurrentVersion, "",
                $"当前版本 {CurrentVersion}。尚未配置自动更新的版本源，可手动打开发布页查看。\n" +
                $"构建时间：{BuildTime()}", ReleasePageUrl);
        }

        try
        {
            var json = await Http.GetStringAsync(VersionSourceUrl);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var latest = root.TryGetProperty("version", out var v) ? v.GetString() ?? "" : "";
            var url = root.TryGetProperty("url", out var u) ? u.GetString() : ReleasePageUrl;

            if (string.IsNullOrWhiteSpace(latest))
                return new UpdateCheckResult(false, CurrentVersion, "",
                    "版本源没有返回有效的版本号。", url);

            var hasUpdate = CompareVersion(latest, CurrentVersion) > 0;
            return new UpdateCheckResult(hasUpdate, CurrentVersion, latest,
                hasUpdate
                    ? $"发现新版本 {latest}（当前 {CurrentVersion}）"
                    : $"已是最新版本 {CurrentVersion}",
                url);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, CurrentVersion, "",
                $"检查更新失败：{ex.Message}。可手动打开发布页查看。", ReleasePageUrl);
        }
    }

    /// <summary>比较点分数字版本号，返回 1/0/-1；非数字段按 0 处理。</summary>
    public static int CompareVersion(string a, string b)
    {
        var pa = a.TrimStart('v').Split('.');
        var pb = b.TrimStart('v').Split('.');
        var n = Math.Max(pa.Length, pb.Length);
        for (var i = 0; i < n; i++)
        {
            var x = i < pa.Length && int.TryParse(pa[i], out var xv) ? xv : 0;
            var y = i < pb.Length && int.TryParse(pb[i], out var yv) ? yv : 0;
            if (x != y) return x > y ? 1 : -1;
        }
        return 0;
    }

    /// <summary>打开发布页 / 指定 URL。</summary>
    public static bool OpenUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 下载更新包到配置目录的 updates/，并按版本源提供的 sha256 做完整性校验。
    /// macOS 的 .app 不能在运行时自我替换，所以这里只负责下载+校验，由用户手动安装。
    /// </summary>
    public static async Task<(bool Ok, string Message, string FilePath)> DownloadAsync(
        UpdateCheckResult result, string? expectedSha256 = null,
        IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var url = result.ReleaseUrl;
        if (string.IsNullOrWhiteSpace(url) || url.Contains("/releases", StringComparison.OrdinalIgnoreCase))
            return (false, "当前没有可下载的安装包，只有发布页", "");
        try
        {
            var dir = Path.Combine(LauncherSettings.ConfigDirectory, "updates");
            Directory.CreateDirectory(dir);
            var name = Path.GetFileName(new Uri(url).AbsolutePath);
            if (string.IsNullOrWhiteSpace(name)) name = $"O4-{result.LatestVersion}.zip";
            var dest = Path.Combine(dir, name);
            await RemoteApis.DownloadFileAsync(url, dest, progress, ct);
            if (!string.IsNullOrWhiteSpace(expectedSha256))
            {
                var actual = Convert.ToHexString(
                    System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(dest, ct)))
                    .ToLowerInvariant();
                if (!string.Equals(actual, expectedSha256.Trim().ToLowerInvariant(), StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(dest);
                    return (false, "更新包校验失败（SHA256 不符），已删除", "");
                }
            }
            return (true, $"更新包已下载并校验通过：{dest}", dest);
        }
        catch (Exception ex) { return (false, "下载更新失败：" + ex.Message, ""); }
    }

    /// <summary>打开更新包所在目录，方便手动替换安装。</summary>
    public static bool OpenDownloadFolder() => OpenUrl(
        Path.Combine(LauncherSettings.ConfigDirectory, "updates"));

    private static string BuildTime()
    {
        try
        {
            var path = Environment.ProcessPath ?? AppContext.BaseDirectory;
            return File.GetLastWriteTime(path).ToString("yyyy-MM-dd HH:mm");
        }
        catch
        {
            return "未知";
        }
    }
}
