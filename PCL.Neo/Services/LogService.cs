using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using Avalonia.Threading;

namespace PCL.Neo.Services;

/// <summary>日志里的一行。</summary>
public sealed record LogLine(string Time, string Text, string Level)
{
    /// <summary>错误行染红（界面上按 Level 用不同画刷）。</summary>
    public bool IsError => Level == "ERR";

    public bool IsWarn => Level == "WRN";
}

/// <summary>
/// 启动器日志：内存里保留最近 N 行给「设置 → 运行日志」看，同时按天追加到文件。
/// 所有写入口都可以从后台线程调用，内部会切回 UI 线程再改集合。
/// </summary>
public sealed class LogService
{
    /// <summary>内存里最多保留多少行（再多就把最早的丢掉）。</summary>
    private const int MaxLines = 800;

    private readonly object _fileLock = new();

    public ObservableCollection<LogLine> Lines { get; } = [];

    public static string LogDirectory { get; } = Path.Combine(LauncherSettings.ConfigDirectory, "logs");

    public static string LogFile { get; } =
        Path.Combine(LogDirectory, $"launcher-{DateTime.Now:yyyy-MM-dd}.log");

    public LogService()
    {
        Append("INF", $"日志文件：{LogFile}");
    }

    /// <summary>写一行日志。level 取 INF / WRN / ERR。</summary>
    public void Append(string level, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var line = new LogLine(DateTime.Now.ToString("HH:mm:ss"), text.TrimEnd(), level);

        try
        {
            if (Dispatcher.UIThread.CheckAccess()) Push(line);
            else Dispatcher.UIThread.Post(() => Push(line));
        }
        catch
        {
            // 调度器还没起来（极早期的构造期日志）：只落文件
        }

        WriteFile(level, line);
    }

    public void Info(string text) => Append("INF", text);

    public void Warn(string text) => Append("WRN", text);

    public void Error(string text) => Append("ERR", text);

    private void Push(LogLine line)
    {
        Lines.Add(line);
        while (Lines.Count > MaxLines) Lines.RemoveAt(0);
    }

    public void Clear()
    {
        if (Dispatcher.UIThread.CheckAccess()) Lines.Clear();
        else Dispatcher.UIThread.Post(Lines.Clear);
    }

    private void WriteFile(string level, LogLine line)
    {
        try
        {
            lock (_fileLock)
            {
                Directory.CreateDirectory(LogDirectory);
                File.AppendAllText(LogFile,
                    $"[{DateTime.Now:yyyy-MM-dd} {line.Time}] {level} {line.Text}{Environment.NewLine}",
                    Encoding.UTF8);
            }
        }
        catch (Exception ex)
        {
            // 写文件失败不影响主流程，只在终端留个痕迹
            Console.WriteLine($"[Log] 写文件失败：{ex.Message}");
        }
    }
}
