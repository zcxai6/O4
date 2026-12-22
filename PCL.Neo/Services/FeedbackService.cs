using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia.Input;
using Avalonia.Input.Platform;

namespace PCL.Neo.Services;

/// <summary>
/// 反馈渠道。参考 PCL-CE 的「设置 → 反馈」思路，按 O4 私人仓库现状精简：
/// 不拉远端反馈板（需要账号与服务端），改为「直接提交 Issue + 附带环境信息/日志」的实用路径。
/// </summary>
public static class FeedbackService
{
    private const string VersionText = "1.0.0";

    public static string IssuesUrl => "https://github.com/zcxai6/O4/issues/new";

    public static string NewIssueUrl =>
        IssuesUrl + "?title=" + Uri.EscapeDataString("[反馈] ") +
        "&body=" + Uri.EscapeDataString(EnvironmentInfo());

    /// <summary>给反馈用的环境信息（不含任何账号、Token、路径里的敏感凭据）。</summary>
    public static string EnvironmentInfo()
    {
        var os = OperatingSystem.IsMacOS() ? "macOS"
            : OperatingSystem.IsWindows() ? "Windows"
            : OperatingSystem.IsLinux() ? "Linux" : "其他";
        return "请描述遇到的问题、复现步骤，并贴上相关日志：\n\n" +
               "---\n" +
               $"O4 版本：{VersionText}\n" +
               $"系统：{os} {RuntimeInformation.OSDescription.Trim()}\n" +
               $"架构：{RuntimeInformation.OSArchitecture}\n" +
               $"运行时：.NET {Environment.Version}\n" +
               $"构建时间：{BuildTime()}\n";
    }

    public static string RecentLogText(int maxLines = 200)
    {
        try
        {
            var path = LogService.LogFile;
            if (!File.Exists(path)) return "（日志文件尚未生成）";
            var lines = File.ReadAllLines(path);
            var start = Math.Max(0, lines.Length - maxLines);
            return string.Join(Environment.NewLine, lines[start..]);
        }
        catch (Exception ex)
        {
            return "（读取日志失败：" + ex.Message + "）";
        }
    }

    public static async Task<bool> CopyToClipboardAsync(string text)
    {
        try
        {
            var clipboard = Avalonia.Application.Current
                ?.PlatformSettings is not null
                ? (Avalonia.Application.Current.ApplicationLifetime as
                    Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)
                    ?.MainWindow?.Clipboard
                : null;
            if (clipboard is null) return false;
            await clipboard.SetTextAsync(text);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool OpenIssuePage()
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(NewIssueUrl) { UseShellExecute = true }); return true; }
        catch { return false; }
    }

    public static bool OpenLogFile()
    {
        try
        {
            var path = LogService.LogFile;
            if (!File.Exists(path)) return false;
            ProcessStartInfo psi;
            if (OperatingSystem.IsMacOS())
            {
                psi = new ProcessStartInfo("open") { UseShellExecute = false };
                psi.ArgumentList.Add("-t");
                psi.ArgumentList.Add(path);
            }
            else if (OperatingSystem.IsLinux())
            {
                psi = new ProcessStartInfo("xdg-open") { UseShellExecute = false };
                psi.ArgumentList.Add(path);
            }
            else
            {
                psi = new ProcessStartInfo { FileName = path, UseShellExecute = true };
            }
            Process.Start(psi);
            return true;
        }
        catch
        {
            return false;
        }
    }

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
