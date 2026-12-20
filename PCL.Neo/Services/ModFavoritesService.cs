using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PCL.Neo.Services;

/// <summary>
/// Modrinth 资源收藏夹。移植自 PCL-Community/PCL-CE 的 CompFavorites，做了精简：
/// 本地持久化收藏的工程 ID 列表（不需要账号同步），存到配置目录 favorites.json。
/// 读写全程走 Utf8JsonWriter / JsonDocument，零反射，兼容 PublishTrimmed。
/// </summary>
public static class ModFavoritesService
{
    private static string FilePath => Path.Combine(LauncherSettings.ConfigDirectory, "favorites.json");

    private static readonly object Lock = new();
    private static HashSet<string>? _ids;

    private static HashSet<string> Ids
    {
        get
        {
            lock (Lock)
            {
                _ids ??= Load();
                return _ids;
            }
        }
    }

    /// <summary>收藏的工程 ID（快照）。</summary>
    public static IReadOnlyList<string> All
    {
        get { lock (Lock) return Ids.ToList(); }
    }

    public static bool IsFavorite(string id) =>
        !string.IsNullOrWhiteSpace(id) && Ids.Contains(id);

    /// <summary>切换收藏状态，返回切换后是否为收藏。</summary>
    public static bool Toggle(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        lock (Lock)
        {
            var nowFavorite = !Ids.Add(id);
            if (!nowFavorite) Ids.Remove(id);
            Save();
            return nowFavorite;
        }
    }

    private static HashSet<string> Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using var doc = JsonDocument.Parse(File.ReadAllText(FilePath));
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in doc.RootElement.EnumerateArray())
                    if (el.ValueKind == JsonValueKind.String)
                    {
                        var s = el.GetString();
                        if (!string.IsNullOrWhiteSpace(s)) ids.Add(s);
                    }
            }
            return ids;
        }
        catch
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(LauncherSettings.ConfigDirectory);
            var tmp = FilePath + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var w = new Utf8JsonWriter(fs, new JsonWriterOptions { Indented = true }))
            {
                w.WriteStartArray();
                foreach (var id in Ids) w.WriteStringValue(id);
                w.WriteEndArray();
            }
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch
        {
            // 收藏保存失败不该影响主流程，下次启动从磁盘重读
        }
    }
}
