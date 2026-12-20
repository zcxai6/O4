using System;
using System.Diagnostics;
using System.IO;

namespace PCL.Neo.Services;

/// <summary>
/// 网络端口调试桥：在启用时拉起内置的 pclmcp（MCP / JSON-RPC over HTTP），
/// 仅监听本机回环地址 127.0.0.1:7322。启动器界面卡住 / 加载慢时，
/// 可用浏览器打开 http://127.0.0.1:7322 进行本地调试。开关见「设置 → 杂项」。
/// </summary>
public sealed class DebugBridgeService
{
    public const string DefaultHost = "127.0.0.1";
    public const int DefaultPort = 7322;

    private readonly LauncherSettings _settings;
    private readonly LogService _log;
    private readonly object _sync = new();
    private Process? _process;
    private volatile bool _stopped;

    public DebugBridgeService(LauncherSettings settings, LogService log)
    {
        _settings = settings;
        _log = log;
    }

    /// <summary>本地调试访问地址（与 pclmcp 默认端口一致）。</summary>
    public string Url => $"http://{DefaultHost}:{DefaultPort}";

    /// <summary>
    /// 调试桥是否真的在跑。设置开关只是「允许启动」：端口被占用、pclmcp 缺失或
    /// 进程启动后立刻退出时，开关仍为开但服务并不可用 —— 状态页必须显示这个事实。
    /// </summary>
    public bool IsRunning
    {
        get
        {
            lock (_sync)
            {
                if (_process is null) return false;
                try { return !_process.HasExited; }
                catch { return false; }
            }
        }
    }

    /// <summary>启动调试桥（若开关关闭或找不到二进制则跳过）。</summary>
    public void Start()
    {
        // 9(b)：退出清理之后，后台 Task.Run 里的延迟 Start 不许再把进程拉起来。
        lock (_sync)
        {
            if (_stopped) return;
        }

        if (!_settings.EnableDebugBridge)
        {
            _log.Info("网络端口调试桥：已关闭（设置 → 后台设置可开启）");
            return;
        }

        var exe = ResolveBinary();
        if (string.IsNullOrEmpty(exe))
        {
            _log.Warn("网络端口调试桥：未找到 pclmcp，调试桥不可用（请确认安装包完整）");
            return;
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            // 游戏目录来自用户输入，逐项传参而不是拼字符串（引号闭合会注入额外开关）。
            psi.ArgumentList.Add("--host");
            psi.ArgumentList.Add(DefaultHost);
            psi.ArgumentList.Add("--port");
            psi.ArgumentList.Add(DefaultPort.ToString(System.Globalization.CultureInfo.InvariantCulture));
            psi.ArgumentList.Add("--root");
            psi.ArgumentList.Add(_settings.GameDirectory);

            var p = ChildProcessRegistry.Start(psi);
            p.OutputDataReceived += (_, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data)) _log.Info("[pclmcp] " + e.Data);
            };
            p.ErrorDataReceived += (_, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data)) _log.Warn("[pclmcp] " + e.Data);
            };
            p.Exited += (_, _) => _log.Info("[pclmcp] 调试桥已退出");
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();

            lock (_sync)
            {
                if (_stopped)
                {
                    // Start 期间刚好触发退出：立刻结束，别留下孤儿进程。
                    try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch { }
                    p.Dispose();
                    return;
                }

                _process = p;
            }

            _log.Info($"网络端口调试桥已启动：{Url}（仅本机可访问）");
        }
        catch (System.Exception ex)
        {
            _log.Error($"网络端口调试桥启动失败：{ex.Message}");
        }
    }

    /// <summary>停止调试桥（9b：整棵进程树 + 等待退出 + 释放句柄）。</summary>
    public void Stop()
    {
        Process? p;
        lock (_sync)
        {
            _stopped = true;
            p = _process;
            _process = null;
        }

        if (p is null) return;
        try
        {
            if (!p.HasExited)
            {
                p.Kill(entireProcessTree: true);
                p.WaitForExit(2000);
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[pclmcp] 结束进程时出错：{ex.Message}");
        }
        finally
        {
            try { p.Dispose(); } catch { }
        }

        _log.Info("[pclmcp] 调试桥已停止并释放");
    }

    private static string ResolveBinary()
    {
        // 1) 应用包内内置：.app/Contents/Resources/pclmcp
        foreach (var rel in new[]
                 {
                     Path.Combine("..", "Resources", "pclmcp"),
                     Path.Combine("Resources", "pclmcp"),
                     "pclmcp"
                 })
        {
            var p = Path.Combine(AppContext.BaseDirectory, rel);
            if (File.Exists(p)) return p;
        }

        // 2) 开发目录：仓库内的 C++ 构建产物
        var dev = Path.Combine(AppContext.BaseDirectory, "..", "..", "pclcpp", "build", "mcp", "pclmcp");
        if (File.Exists(dev)) return dev;

        // 3) 系统 PATH
        var env = System.Environment.GetEnvironmentVariable("PATH") ?? "";
        var ext = OperatingSystem.IsWindows() ? ".exe" : "";
        foreach (var dir in env.Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            var full = Path.Combine(dir, "pclmcp" + ext);
            if (File.Exists(full)) return full;
        }

        return "";
    }
}
