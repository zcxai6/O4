using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace PCL.Neo.Services;

/// <summary>
/// 9(b)：启动器拉起的「非游戏」子进程登记表。
///
/// 为什么需要它：退出时只调 DebugBridgeService.Stop() / TaowaService.Leave() 不够 ——
/// pclcli 的下载 / 探测 / 安装器、java 安装器这些都是短命子进程，退出瞬间可能正在跑，
/// 而 `using var p` 只 Dispose 句柄、不会结束进程，于是启动器关了它们还在后台活动。
/// 这里把所有非游戏子进程统一登记，退出时一次性 Kill(entireProcessTree) + WaitForExit。
///
/// 明确**不登记**：GameBackend.Launch 返回的 pclcli launch --run（游戏进程及其 JVM 子进程），
/// 用户要求「除游戏以外」，游戏要能继续跑。
/// </summary>
public static class ChildProcessRegistry
{
    private static readonly object Sync = new();
    private static readonly HashSet<Process> Alive = new();

    /// <summary>登记一个由启动器拉起的子进程；进程退出时自动从表里移除。</summary>
    public static Process Track(Process process)
    {
        lock (Sync) Alive.Add(process);
        try
        {
            process.EnableRaisingEvents = true;
            process.Exited += (_, _) =>
            {
                lock (Sync) Alive.Remove(process);
            };
        }
        catch
        {
            // 某些平台不允许开启 Exited；KillAll 里仍会用 HasExited 跳过已结束的进程
        }

        return process;
    }

    /// <summary>
    /// 启动并登记一个非游戏子进程。所有调用点都走这里，避免漏登记。
    /// 游戏进程（GameBackend.Launch）必须继续用 Process.Start，不能走这里。
    /// </summary>
    public static Process Start(ProcessStartInfo psi)
    {
        var p = Process.Start(psi)
                ?? throw new InvalidOperationException($"无法启动子进程：{psi.FileName}");
        return Track(p);
    }

    /// <summary>当前仍被跟踪的进程数（后台设置页可展示）。</summary>
    public static int Count
    {
        get
        {
            lock (Sync) return Alive.Count;
        }
    }

    /// <summary>
    /// 退出清理：杀掉所有仍存活的非游戏子进程（含它们的整棵进程树）。
    /// 同步执行、有超时，避免退出流程卡死在游戏或僵死进程上。
    /// </summary>
    public static int KillAll(Action<string>? log = null)
    {
        List<Process> snapshot;
        lock (Sync) snapshot = Alive.ToList();

        var killed = 0;
        foreach (var p in snapshot)
        {
            try
            {
                if (p.HasExited) continue;
                var name = SafeName(p);
                p.Kill(entireProcessTree: true);
                p.WaitForExit(2000);
                killed++;
                log?.Invoke($"[退出清理] 已结束非游戏子进程 {name} (PID {p.Id})");
            }
            catch (Exception ex)
            {
                // 已退出 / 权限不足 / 句柄已释放：都不该阻塞退出
                log?.Invoke($"[退出清理] 进程结束失败：{ex.Message}");
            }
            finally
            {
                lock (Sync) Alive.Remove(p);
            }
        }

        log?.Invoke(killed == 0
            ? "[退出清理] 没有残留的非游戏子进程"
            : $"[退出清理] 共结束 {killed} 个非游戏子进程（游戏进程未触碰）");
        return killed;
    }

    private static string SafeName(Process p)
    {
        try { return p.ProcessName; }
        catch { return "子进程"; }
    }
}
