using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PCL.Neo.Services;

/// <summary>
/// 实例管理：重命名 / 打开目录 / 导出 zip。移植自 PCL-Community/PCL-CE 的
/// InstanceRenameService + PageInstanceExportViewModel，去掉 PCL-CE 基建依赖。
/// 重命名只针对官方布局（versions/&lt;id&gt;）；多实例布局的目录改名涉及 instance.cfg 等，保持原样并明确报错。
/// </summary>
public static class InstanceManager
{
    /// <summary>实例重命名结果。</summary>
    public sealed record RenameResult(bool Ok, string OldId, string NewId, string Message);

    /// <summary>
    /// 重命名实例：目录改名 + json/jar 改名 + json 内 id 字段替换。
    /// versionJson 是该实例的 <c>&lt;id&gt;.json</c> 路径，由 GameInstance.VersionJson 提供。
    /// </summary>
    public static RenameResult Rename(string versionJson, string oldId, string newId, string rootDirectory)
    {
        newId = newId.Trim();
        if (string.IsNullOrWhiteSpace(newId))
            return new RenameResult(false, oldId, newId, "新名字不能为空");
        if (newId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return new RenameResult(false, oldId, newId, "新名字包含文件名不允许的字符");
        if (string.Equals(oldId, newId, StringComparison.Ordinal))
            return new RenameResult(false, oldId, newId, "新名字和旧名字相同");
        if (!File.Exists(versionJson))
            return new RenameResult(false, oldId, newId, "找不到实例的 json 文件，无法重命名");

        var instanceDir = Path.GetDirectoryName(versionJson);
        if (string.IsNullOrWhiteSpace(instanceDir) || !Directory.Exists(instanceDir))
            return new RenameResult(false, oldId, newId, "找不到实例目录");

        // 只允许官方布局：实例目录必须是 <root>/versions/<id>
        var versionsDir = Path.GetFullPath(Path.Combine(rootDirectory, "versions"))
            .TrimEnd(Path.DirectorySeparatorChar);
        var fullDir = Path.GetFullPath(instanceDir).TrimEnd(Path.DirectorySeparatorChar);
        if (!string.Equals(Path.GetDirectoryName(fullDir), versionsDir, StringComparison.OrdinalIgnoreCase))
            return new RenameResult(false, oldId, newId, "多实例布局暂不支持重命名（涉及实例配置文件）");

        var newDir = Path.Combine(versionsDir, newId);
        if (Directory.Exists(newDir))
            return new RenameResult(false, oldId, newId, "目标名字的实例目录已存在");

        var tempDir = Path.Combine(versionsDir, newId + "_pclrename_temp");
        if (Directory.Exists(tempDir))
            TryDeleteDir(tempDir);

        try
        {
            // 两步改名，处理"只改大小写"的情况（Windows 上大小写不敏感，一步 Move 会被当成同名）
            Directory.Move(fullDir, tempDir);
            Directory.Move(tempDir, newDir);
        }
        catch (Exception ex)
        {
            try { if (Directory.Exists(tempDir)) Directory.Move(tempDir, fullDir); } catch { }
            return new RenameResult(false, oldId, newId, "改名目录失败：" + ex.Message);
        }

        // 改 json / jar 文件名，并替换 json 里的 id 字段
        try
        {
            RenameFileIfExists(newDir, oldId + ".json", newId + ".json");
            RenameFileIfExists(newDir, oldId + ".jar", newId + ".jar");
            RenameNativesDir(newDir, oldId, newId);

            var newJson = Path.Combine(newDir, newId + ".json");
            if (File.Exists(newJson))
            {
                var node = JsonNode.Parse(File.ReadAllText(newJson)) as JsonObject;
                if (node is not null)
                {
                    node["id"] = newId;
                    File.WriteAllText(newJson, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                }
            }
        }
        catch (Exception ex)
        {
            // 文件改名失败就整体回滚目录名，避免留下不一致的实例
            try { Directory.Move(newDir, fullDir); } catch { }
            return new RenameResult(false, oldId, newId, "改名实例文件失败：" + ex.Message);
        }

        return new RenameResult(true, oldId, newId, $"已把 {oldId} 重命名为 {newId}");
    }

    /// <summary>用系统文件管理器打开实例目录。</summary>
    public static bool OpenFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return false;
        try
        {
            ProcessStartInfo psi;
            if (OperatingSystem.IsMacOS())
                psi = new ProcessStartInfo("open") { UseShellExecute = false };
            else if (OperatingSystem.IsLinux())
                psi = new ProcessStartInfo("xdg-open") { UseShellExecute = false };
            else
                psi = new ProcessStartInfo { FileName = path, UseShellExecute = true };
            if (!OperatingSystem.IsWindows()) psi.ArgumentList.Add(path);
            Process.Start(psi);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>把实例目录导出成 zip。返回导出文件路径，失败返回空串。</summary>
    public static string ExportZip(string? instanceDir, string instanceId, string savePath)
    {
        if (string.IsNullOrWhiteSpace(instanceDir) || !Directory.Exists(instanceDir)) return "";
        try
        {
            var dir = Path.GetDirectoryName(savePath);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
            if (File.Exists(savePath)) File.Delete(savePath);
            ZipFile.CreateFromDirectory(instanceDir, savePath, CompressionLevel.Fastest, false);
            return savePath;
        }
        catch (Exception ex)
        {
            throw new IOException("导出失败：" + ex.Message, ex);
        }
    }

    private static void RenameFileIfExists(string dir, string oldName, string newName)
    {
        var oldPath = Path.Combine(dir, oldName);
        var newPath = Path.Combine(dir, newName);
        if (!File.Exists(oldPath)) return;
        if (File.Exists(newPath)) File.Delete(newPath);
        File.Move(oldPath, newPath);
    }

    private static void RenameNativesDir(string dir, string oldId, string newId)
    {
        var oldNatives = Path.Combine(dir, oldId + "-natives");
        if (!Directory.Exists(oldNatives)) return;
        var newNatives = Path.Combine(dir, newId + "-natives");
        if (Directory.Exists(newNatives)) TryDeleteDir(newNatives);
        Directory.Move(oldNatives, newNatives);
    }

    private static void TryDeleteDir(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); } catch { }
    }
}
