using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace PCL.Neo.Services;

/// <summary>
/// 加载器安装失败恢复。移植自 PCL-Community/PCL-CE 的 McInstallRecovery，做了保守精简：
/// 安装前快照 versions 目录，失败 / 取消时只清理「本次新建」的版本目录，且仅当里面没有用户数据
/// （mods / saves / config 等）——绝不碰安装前已存在的版本，也不递归删玩家数据。
/// </summary>
public static class InstallRecovery
{
    /// <summary>这些子目录/文件出现即视为用户数据，遇到就保留目录，只清安装残留。</summary>
    private static readonly string[] UserDataNames =
    [
        "mods", "saves", "resourcepacks", "shaderpacks", "config", "logs", "crash-reports", "screenshots"
    ];

    /// <summary>安装会话快照。</summary>
    public sealed class Session
    {
        public required string GameRoot { get; init; }
        public required HashSet<string> VersionsBefore { get; init; }
        public string? TargetId { get; set; }
    }

    /// <summary>安装开始前调用：记录 versions 目录现状。</summary>
    public static Session Begin(string gameRoot)
    {
        var dir = Path.Combine(gameRoot, "versions");
        var before = Directory.Exists(dir)
            ? Directory.GetDirectories(dir).Select(Path.GetFileName).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return new Session { GameRoot = gameRoot, VersionsBefore = before };
    }

    /// <summary>
    /// 安装成功：不做任何清理（新建版本保留）。目标版本若之前不存在，记录到 session.TargetId 便于回滚定位。
    /// </summary>
    public static void Commit(Session session, string? targetId)
    {
        if (!string.IsNullOrWhiteSpace(targetId))
            session.TargetId = targetId;
    }

    /// <summary>
    /// 安装失败 / 取消：清理本次新建的不完整版本目录。
    /// 返回清理掉的版本 id 列表（供日志显示）。
    /// </summary>
    public static IReadOnlyList<string> Rollback(Session session, Action<string>? log = null)
    {
        var removed = new List<string>();
        try
        {
            var dir = Path.Combine(session.GameRoot, "versions");
            if (!Directory.Exists(dir)) return removed;

            // 等 1 秒，避免安装器 / 下载线程还没释放文件句柄
            Thread.Sleep(1000);

            var after = Directory.GetDirectories(dir).Select(Path.GetFileName).OfType<string>().ToList();
            var created = after.Where(n => !session.VersionsBefore.Contains(n)).ToList();

            foreach (var name in created)
            {
                var versionDir = Path.Combine(dir, name);
                var json = Path.Combine(versionDir, name + ".json");
                var jar = Path.Combine(versionDir, name + ".jar");

                // json 都没写出来的，基本是半成品，直接清
                if (!File.Exists(json))
                {
                    if (TryDeleteVersionDir(versionDir, log))
                        removed.Add(name);
                    continue;
                }

                // json 有但 jar 缺：可能是"只写元数据"的 Fabric 安装（正常），也可能是中断。
                // 保守起见：有用户数据就只留着，否则清掉，避免留下不能启动的实例。
                if (!File.Exists(jar) && TryDeleteVersionDir(versionDir, log))
                    removed.Add(name);
            }

            // 若目标版本是本次新建且被判为不完整，日志里明确说明
            foreach (var id in removed)
                log?.Invoke($"[InstallRecovery] 已清理未完成版本：{id}");
        }
        catch (Exception ex)
        {
            log?.Invoke($"[InstallRecovery] 回滚失败（不影响已有版本）：{ex.Message}");
        }
        return removed;
    }

    private static bool TryDeleteVersionDir(string versionDir, Action<string>? log)
    {
        try
        {
            // 只要有用户数据就绝不递归删
            if (UserDataNames.Any(n =>
                    File.Exists(Path.Combine(versionDir, n)) || Directory.Exists(Path.Combine(versionDir, n))))
            {
                log?.Invoke($"[InstallRecovery] 目录含用户数据，保留：{versionDir}");
                return false;
            }
            Directory.Delete(versionDir, recursive: true);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
