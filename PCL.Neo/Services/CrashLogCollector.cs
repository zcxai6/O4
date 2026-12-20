using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PCL.Neo.Services;

/// <summary>
/// 收集游戏崩溃相关的日志文件。
/// 从 gameDir 读取 latest.log / debug.log 和 crash-reports/*.txt，交给 CrashAnalyzer 分析。
/// </summary>
public static class CrashLogCollector
{
    private const int MaxFileBytes = 2 * 1024 * 1024; // 单个日志最多读 2MB，防止超大文件卡住

    /// <summary>
    /// 从游戏目录收集日志文本。gameDir 为空或不存在时返回空集合。
    /// </summary>
    public static IReadOnlyList<string> Collect(string? gameDir)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
            return result;

        // 普通日志文件
        foreach (var name in new[] { "latest.log", "debug.log" })
        {
            var path = Path.Combine(gameDir, "logs", name);
            if (File.Exists(path))
                AddSafe(result, path);
        }

        // 崩溃报告：按修改时间倒序，取最近 3 个
        var crashDir = Path.Combine(gameDir, "crash-reports");
        if (Directory.Exists(crashDir))
        {
            var reports = Directory.EnumerateFiles(crashDir, "*.txt")
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .Take(3);
            foreach (var path in reports)
                AddSafe(result, path);
        }

        return result;
    }

    private static void AddSafe(List<string> sink, string path)
    {
        try
        {
            var info = new FileInfo(path);
            string text;
            if (info.Length > MaxFileBytes)
            {
                // 超大日志只取尾部（崩溃信息通常在末尾）
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                fs.Seek(-MaxFileBytes, SeekOrigin.End);
                using var reader = new StreamReader(fs);
                text = reader.ReadToEnd();
            }
            else
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(fs);
                text = reader.ReadToEnd();
            }
            if (!string.IsNullOrWhiteSpace(text))
                sink.Add($"===== {Path.GetFileName(path)} =====\n{text}");
        }
        catch
        {
            // 日志文件可能正被游戏占用 / 已删除，读不到就跳过，不该因此影响崩溃分析
        }
    }
}
