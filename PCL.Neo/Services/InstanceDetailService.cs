using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace PCL.Neo.Services;

/// <summary>实例内容条目（存档 / 模组 / 资源包 / 截图等）。</summary>
public sealed record InstanceEntry(string Name, string Path, string Kind, long Size, string SizeText);

/// <summary>
/// 全套实例管理的目录层：按 PCL-CE 的 Instance 模块，把实例自己的目录逐类列出，
/// 支持打开、统计与存档备份。只碰实例目录，不改版本文件。
/// </summary>
public static class InstanceDetailService
{
    public static readonly IReadOnlyList<string> Categories =
        ["mods", "saves", "resourcepacks", "shaderpacks", "screenshots", "config", "datapacks"];

    public static IReadOnlyList<InstanceEntry> List(GameInstance instance, string category)
    {
        if (!Categories.Contains(category)) return [];
        var dir = Path.Combine(instance.GameDir, category);
        if (!Directory.Exists(dir)) return [];
        return Directory.EnumerateFileSystemEntries(dir)
            .Select(p =>
            {
                var size = Size(p);
                return new InstanceEntry(Path.GetFileName(p), p,
                    Directory.Exists(p) ? "目录" : Path.GetExtension(p).TrimStart('.'),
                    size, SizeText(size));
            })
            .OrderByDescending(e => e.Size)
            .ToList();
    }

    public static string Summary(GameInstance instance)
    {
        var parts = Categories
            .Select(c => (Name: c, Count: Directory.Exists(Path.Combine(instance.GameDir, c))
                ? Directory.EnumerateFileSystemEntries(Path.Combine(instance.GameDir, c)).Count() : 0))
            .Where(x => x.Count > 0)
            .Select(x => $"{x.Name} {x.Count}");
        var s = string.Join(" · ", parts);
        return string.IsNullOrEmpty(s) ? "这个实例还没有内容目录" : s;
    }

    public static bool Open(string path)
    {
        try
        {
            if (!File.Exists(path) && !Directory.Exists(path)) return false;
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            return true;
        }
        catch { return false; }
    }

    /// <summary>把单个存档打包成 zip 备份，放在实例目录下 backups/。</summary>
    public static string BackupSave(GameInstance instance, string saveDir)
    {
        if (!Directory.Exists(saveDir)) throw new DirectoryNotFoundException(saveDir);
        var backups = Path.Combine(instance.GameDir, "backups");
        Directory.CreateDirectory(backups);
        var dest = Path.Combine(backups,
            $"{Path.GetFileName(saveDir)}-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
        System.IO.Compression.ZipFile.CreateFromDirectory(saveDir, dest);
        return dest;
    }

    private static long Size(string path)
    {
        try
        {
            if (File.Exists(path)) return new FileInfo(path).Length;
            return Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                .Sum(f => new FileInfo(f).Length);
        }
        catch { return 0; }
    }

    private static string SizeText(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:F1} KB",
        < 1024L * 1024 * 1024 => $"{bytes / 1024.0 / 1024:F1} MB",
        _ => $"{bytes / 1024.0 / 1024 / 1024:F2} GB"
    };
}
