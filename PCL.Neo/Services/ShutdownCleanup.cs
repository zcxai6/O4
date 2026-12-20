using System;
using System.Threading;
using CommunityToolkit.Mvvm.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;

namespace PCL.Neo.Services;

/// <summary>
/// 9(b) 统一退出清理：启动器真正退出时，结束**除游戏以外**的所有后台活动。
///
/// 顺序很重要：
/// 1. 先让下载队列停止派发并取消所有任务（避免清理过程中又拉起新的子进程）；
/// 2. 再停调试桥 / 陶瓦核心（它们各自 Kill 整棵进程树）；
/// 3. ChildProcessRegistry.KillAll 兜底，清掉任何仍在跑的 pclcli / 安装器子进程；
/// 4. 最后 flush 设置（否则最后 400ms 内的改动会丢盘），并停掉延迟写定时器。
///
/// 明确不做：不碰 GameBackend.Launch 返回的游戏进程及其 JVM 子进程 ——
/// 游戏进程没有登记进 ChildProcessRegistry，用户要求「除游戏以外」。
///
/// 后台启动模式（HideMainWindow 只是 Window.Hide()）不会触发 Closing，
/// 因此隐藏窗口 / 游戏退出后 RestoreMainWindow 不会误清。
/// </summary>
public static class ShutdownCleanup
{
    private static int _ran;

    public static bool HasRun => Volatile.Read(ref _ran) != 0;

    public static void RunOnce()
    {
        if (Interlocked.Exchange(ref _ran, 1) != 0) return;

        LogService? log = null;
        try
        {
            var provider = Ioc.Default;
            log = provider.GetService<LogService>();
            log?.Info("[退出清理] 开始：停止后台任务与子进程（游戏进程保留）");

            // 1. 取消所有后台下载，阻止 Pump 再放行
            Try("下载队列", () => provider.GetService<DownloadManager>()?.CancelAll(), log);

            // 2. 两个常驻后台服务
            Try("网络端口调试桥", () => provider.GetService<DebugBridgeService>()?.Stop(), log);
            Try("陶瓦联机核心", () => provider.GetService<TaowaService>()?.Shutdown(), log);

            // 3. 兜底：登记表里任何还活着的非游戏子进程
            Try("子进程登记表", () => ChildProcessRegistry.KillAll(m => log?.Info(m)), log);

            // 4. 先 flush 再停定时器，保证 settings.json 是最新值
            Try("设置落盘", () => provider.GetService<LauncherSettings>()?.FlushAndStop(), log);

            log?.Info("[退出清理] 完成：除游戏外没有后台活动残留");
        }
        catch (Exception ex)
        {
            log?.Error($"[退出清理] 异常：{ex.Message}");
        }
    }

    private static void Try(string name, Action action, LogService? log)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            log?.Warn($"[退出清理] {name} 失败：{ex.Message}");
        }
    }
}
