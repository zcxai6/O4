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
    string? ReleaseUrl,
    string? DownloadUrl = null,
    string? Sha256 = null);

/// <summary>
/// 自动更新检查与安装。仓库已公开，版本源直接读 GitHub raw 的 version.json：
///   {"version":"1.0.1","url":"https://.../O4-1.0.1-arm64.zip","sha256":"..."}
/// 安装分两步：APP 下载更新包并写更新数据后自行退出，由随包分发的 apply-update.sh
/// 在进程结束后替换 APP 再重启 —— macOS 不能在运行时替换正在执行的 .app。
/// </summary>
public sealed class UpdateCheckService
{
    /// <summary>当前版本（与 Info.plist / csproj 一致）。</summary>
    public static string CurrentVersion => "1.0.0";

    /// <summary>更新包架构标识：arm64 / x64。</summary>
    public static string CurrentArch => System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture switch
    {
        System.Runtime.InteropServices.Architecture.Arm64 => "arm64",
        _ => "x64"
    };

    /// <summary>发布页（用户手动查看用）。</summary>
    public static string ReleasePageUrl => "https://github.com/zcxai6/O4/releases";

    /// <summary>
    /// 版本源（公开仓库 raw，匿名可读）。返回 JSON：
    /// {"version":"1.0.1","url":"https://...zip","sha256":"..."}
    /// </summary>
    public static string VersionSourceUrl =>
        "https://raw.githubusercontent.com/zcxai6/O4/main/version.json";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };

    public static async Task<UpdateCheckResult> CheckAsync()
    {
        try
        {
            var json = await Http.GetStringAsync(VersionSourceUrl);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var latest = root.TryGetProperty("version", out var v) ? v.GetString() ?? "" : "";
            var url = root.TryGetProperty("url", out var u) ? u.GetString() : null;
            var sha = root.TryGetProperty("sha256", out var s) ? s.GetString() : null;

            if (string.IsNullOrWhiteSpace(latest))
                return new UpdateCheckResult(false, CurrentVersion, "",
                    "版本源没有返回有效的版本号。", ReleasePageUrl);

            var hasUpdate = CompareVersion(latest, CurrentVersion) > 0;
            var msg = hasUpdate
                ? $"发现新版本 {latest}（当前 {CurrentVersion}），可一键更新"
                : $"已是最新版本 {CurrentVersion}";
            return new UpdateCheckResult(hasUpdate, CurrentVersion, latest, msg,
                ReleasePageUrl, url, sha);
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

    /// <summary>下载更新包到配置目录的 updates/，按 sha256 校验。</summary>
    public static async Task<(bool Ok, string Message, string FilePath)> DownloadAsync(
        UpdateCheckResult result, string? expectedSha256 = null,
        IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var url = result.DownloadUrl;
        if (string.IsNullOrWhiteSpace(url))
            return (false, "版本源没有提供可下载的更新包，请打开发布页手动下载", "");
        url = url.Replace("{arch}", CurrentArch, StringComparison.OrdinalIgnoreCase)
                 .Replace("{version}", result.LatestVersion, StringComparison.OrdinalIgnoreCase);
        try
        {
            var dir = Path.Combine(LauncherSettings.ConfigDirectory, "updates");
            Directory.CreateDirectory(dir);
            var name = Path.GetFileName(new Uri(url).AbsolutePath);
            if (string.IsNullOrWhiteSpace(name)) name = $"O4-{result.LatestVersion}.zip";
            var dest = Path.Combine(dir, name);
            await RemoteApis.DownloadFileAsync(url, dest, progress, ct);
            var sha = expectedSha256 ?? result.Sha256;
            if (!string.IsNullOrWhiteSpace(sha))
            {
                var actual = Convert.ToHexString(
                    System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(dest, ct)))
                    .ToLowerInvariant();
                if (!string.Equals(actual, sha.Trim().ToLowerInvariant(), StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(dest);
                    return (false, "更新包校验失败（SHA256 不符），已删除", "");
                }
            }
            return (true, $"更新包已下载并校验通过：{dest}", dest);
        }
        catch (Exception ex) { return (false, "下载更新失败：" + ex.Message, ""); }
    }

    /// <summary>
    /// 写入更新数据并交给替换脚本，随后退出 APP。
    /// 仅 macOS 的 .app 支持脚本替换；其它平台提示手动安装。
    /// </summary>
    public static (bool Ok, string Message) ApplyUpdateAndExit(string archivePath)
    {
        if (!OperatingSystem.IsMacOS())
            return (false, "当前平台暂不支持自动替换，请打开发布页手动安装");

        try
        {
            var appBundle = FindAppBundle();
            if (appBundle is null)
                return (false, "无法确定当前 APP 路径，请把更新包解压后手动替换");

            var resDir = Path.Combine(appBundle, "Contents", "Resources");
            var script = Path.Combine(resDir, "apply-update.sh");
            if (!File.Exists(script))
                return (false, "更新脚本缺失（apply-update.sh），请手动替换 APP");

            var pid = Environment.ProcessId;
            var data = new UpdateApplyData(appBundle, archivePath, pid, CurrentVersion, DateTime.UtcNow);
            var dataPath = Path.Combine(LauncherSettings.ConfigDirectory, "updates", "pending.json");
            Directory.CreateDirectory(Path.GetDirectoryName(dataPath)!);
            File.WriteAllText(dataPath, JsonSerializer.Serialize(data));

            var psi = new ProcessStartInfo("/bin/bash")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add(script);
            psi.ArgumentList.Add(appBundle);
            psi.ArgumentList.Add(archivePath);
            psi.ArgumentList.Add(pid.ToString());
            Process.Start(psi);

            if (Avalonia.Application.Current?.ApplicationLifetime is
                Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime lifetime)
                lifetime.Shutdown();
            return (true, "更新包已就绪，启动器正在退出，稍后会自动替换为新版本并重启");
        }
        catch (Exception ex)
        {
            return (false, "启动更新失败：" + ex.Message);
        }
    }

    /// <summary>从当前进程路径往上找 .app 根目录。</summary>
    private static string? FindAppBundle()
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe)) return null;
        var dir = new DirectoryInfo(Path.GetDirectoryName(exe)!);
        while (dir is not null)
        {
            if (dir.Name.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
                return dir.FullName;
            dir = dir.Parent;
        }
        return null;
    }

    private sealed record UpdateApplyData(
        string AppBundle, string Archive, int Pid, string Version, DateTime CreatedUtc);

    /// <summary>打开更新包所在目录，方便手动查看。</summary>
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
