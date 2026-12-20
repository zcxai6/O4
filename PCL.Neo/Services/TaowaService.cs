using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace PCL.Neo.Services;

/// <summary>陶瓦联机（Taowa）状态。</summary>
public enum TaowaState
{
    NotConfigured,
    Idle,
    Connecting,
    Connected,
    Paused,
    Error
}

/// <summary>
/// 陶瓦联机：基于开源 EasyTier 的虚拟局域网（异地组网）。
/// 与 PCL2 内置的 Taowa 联机同思路——在启动器里直接创建 / 加入房间，
/// 好友加入同一房间后获得虚拟 IP，游戏内「开放局域网」即可互通。
/// 真实组网依赖 EasyTier 核心；核心缺失时仍可生成房间号与虚拟 IP 作为引导。
/// </summary>
public sealed class TaowaService
{
    private const string CodeChars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private const int RoomCodeLength = 12;

    /// <summary>后台保活时核心日志可能一直涨，保留最近 64 KB。</summary>
    private const int MaxLogChars = 64 * 1024;

    private readonly LauncherSettings _settings;
    private readonly object _sync = new();
    private readonly StringBuilder _coreLog = new();
    private Process? _process;
    private volatile bool _stopped;
    private volatile bool _intentionalStop;

    public TaowaService(LauncherSettings settings)
    {
        _settings = settings;
        Initialize();
    }

    public TaowaState State { get; private set; } = TaowaState.NotConfigured;
    public string RoomCode { get; private set; } = "";
    public string VirtualIp { get; private set; } = "";
    public string StatusText { get; private set; } = "";
    public string CoreLog { get { lock (_sync) return _coreLog.ToString(); } }
    public bool IsPaused => State == TaowaState.Paused;

    private string? _corePathCache;

    /// <summary>
    /// 解析出的核心程序绝对路径（空表示未配置 / 未探测到）。
    /// ResolveCore 最多要试 9 个候选路径，缓存一次探测结果；Initialize() 会清空后重探。
    /// </summary>
    public string CorePath => _corePathCache ??= ResolveCore();

    /// <summary>状态变化通知（核心退出、状态切换），由 VM 转发到 UI 线程。</summary>
    public event Action? Changed;

    public void Initialize()
    {
        lock (_sync) _corePathCache = null;
        var core = CorePath;
        if (string.IsNullOrWhiteSpace(core))
        {
            State = TaowaState.NotConfigured;
            StatusText = "没找到联机需要的程序，请确认安装包完整。可到「设置 → 后台设置」查看状态。";
        }
        else
        {
            State = TaowaState.Idle;
            StatusText = "已经准备好了，点「创建房间」就能开始。";
        }

        RoomCode = "";
        VirtualIp = "";
        Changed?.Invoke();
    }

    public void CreateRoom()
    {
        if (_stopped) return;
        RoomCode = GenRoomCode();
        VirtualIp = GenVirtualIp();
        var core = CorePath;
        if (string.IsNullOrWhiteSpace(core))
        {
            State = TaowaState.Error;
            StatusText = $"房间号 {RoomCode} 已生成，但缺少联机程序，暂时还连不上。";
            Changed?.Invoke();
            return;
        }

        try
        {
            StartCore(RoomCode, VirtualIp);
            State = TaowaState.Connected;
            StatusText = $"房间建好了！把房间号 {RoomCode} 发给朋友，再在游戏里点「对局域网开放」，朋友就能进来。";
        }
        catch (Exception ex)
        {
            State = TaowaState.Error;
            StatusText = "没能启动联机：" + ex.Message;
        }

        Changed?.Invoke();
    }

    public void JoinRoom(string code)
    {
        if (_stopped) return;
        code = (code ?? "").Trim();
        if (!IsValidRoomCode(code))
        {
            // 已经在房间里时不要改状态：否则「离开房间」按钮会被隐藏，而核心进程仍在运行。
            StatusText = string.IsNullOrWhiteSpace(code)
                ? "请先输入朋友发来的房间号。"
                : "房间号只能包含字母和数字（最多 32 位），请核对朋友发来的号码。";
            if (State is not (TaowaState.Connected or TaowaState.Connecting)) State = TaowaState.Error;
            Changed?.Invoke();
            return;
        }

        RoomCode = code;
        VirtualIp = GenVirtualIp();
        var core = CorePath;
        if (string.IsNullOrWhiteSpace(core))
        {
            State = TaowaState.Error;
            StatusText = $"已记下房间 {RoomCode}，但缺少联机程序，暂时还连不上。";
            Changed?.Invoke();
            return;
        }

        try
        {
            StartCore(RoomCode, VirtualIp);
            State = TaowaState.Connected;
            StatusText = $"已加入房间 {RoomCode}。在游戏里点「对局域网开放」，等朋友进来就行。";
        }
        catch (Exception ex)
        {
            State = TaowaState.Error;
            StatusText = "加入失败：" + ex.Message;
        }

        Changed?.Invoke();
    }

    public void Leave()
    {
        StopCore();
        RoomCode = "";
        VirtualIp = "";
        lock (_sync) _coreLog.Clear();
        State = string.IsNullOrWhiteSpace(CorePath) ? TaowaState.NotConfigured : TaowaState.Idle;
        StatusText = "已离开房间，可以随时再建一个。";
        Changed?.Invoke();
    }

    /// <summary>暂停：停掉组网，但保留房间号与地址，之后可以原样恢复。</summary>
    public void Pause()
    {
        if (_stopped || State != TaowaState.Connected) return;
        StopCore();
        State = TaowaState.Paused;
        StatusText = $"已暂停联机，房间号 {RoomCode} 还在，点「继续」就能恢复。";
        Changed?.Invoke();
    }

    /// <summary>恢复：用暂停前保留的房间号和地址重新拉起核心。</summary>
    public void Resume()
    {
        if (_stopped || State != TaowaState.Paused) return;
        if (string.IsNullOrWhiteSpace(RoomCode))
        {
            State = string.IsNullOrWhiteSpace(CorePath) ? TaowaState.NotConfigured : TaowaState.Idle;
            StatusText = "房间信息已丢失，请重新创建或加入房间。";
            Changed?.Invoke();
            return;
        }

        try
        {
            StartCore(RoomCode, VirtualIp);
            State = TaowaState.Connected;
            StatusText = $"已恢复房间 {RoomCode}，朋友现在可以进来了。";
        }
        catch (Exception ex)
        {
            State = TaowaState.Error;
            StatusText = "恢复失败：" + ex.Message;
        }

        Changed?.Invoke();
    }

    /// <summary>关闭房间：停核心并作废房间号，朋友无法再用旧号码进入。</summary>
    public void CloseRoom()
    {
        StopCore();
        RoomCode = "";
        VirtualIp = "";
        lock (_sync) _coreLog.Clear();
        State = string.IsNullOrWhiteSpace(CorePath) ? TaowaState.NotConfigured : TaowaState.Idle;
        StatusText = "房间已关闭，想再联机就重新建一个。";
        Changed?.Invoke();
    }

    /// <summary>9(b) 退出专用：停核心 + 清房间号，不再允许重新拉起进程。</summary>
    public void Shutdown()
    {
        _stopped = true;
        StopCore();
        RoomCode = "";
        VirtualIp = "";
        State = TaowaState.Idle;
        StatusText = "启动器已退出，联机服务已停止。";
        Changed?.Invoke();
    }

    // ---------------- 内部 ----------------

    /// <summary>房间号只接受 1–32 位 ASCII 字母数字，防止被拼成额外的命令行参数。</summary>
    private static bool IsValidRoomCode(string code)
    {
        if (code.Length is < 1 or > 32) return false;
        foreach (var c in code)
            if (!char.IsAsciiLetterOrDigit(c)) return false;
        return true;
    }

    private string ResolveCore()
    {
        // 1) 应用包内内置核心（优先）：.app 下 Contents/Resources/taowa（直装二进制）
        foreach (var rel in new[]
                 {
                     Path.Combine("..", "Resources", "taowa"),
                     Path.Combine("..", "Resources", "taowa", "taowa"),
                     Path.Combine("Resources", "taowa"),
                     "taowa",
                     "easytier-core"
                 })
        {
            var p = Path.Combine(AppContext.BaseDirectory, rel);
            if (File.Exists(p)) return p;
        }

        // 2) 系统 PATH（开发 / 便携场景）
        foreach (var name in new[] { "taowa", "easytier-core", "easytier", "terracotta" })
        {
            var found = FindInPath(name);
            if (found is not null) return found;
        }

        return "";
    }

    private static string? FindInPath(string name)
    {
        var env = Environment.GetEnvironmentVariable("PATH") ?? "";
        var ext = OperatingSystem.IsWindows() ? ".exe" : "";
        foreach (var dir in env.Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            var full = Path.Combine(dir, name + ext);
            if (File.Exists(full)) return full;
        }

        return null;
    }

    /// <summary>stdout / stderr / Exited 都会写日志，统一加锁并限制缓冲长度。</summary>
    private void AppendLog(string line)
    {
        lock (_sync)
        {
            _coreLog.AppendLine(line);
            if (_coreLog.Length > MaxLogChars)
                _coreLog.Remove(0, _coreLog.Length - MaxLogChars);
        }
    }

    /// <summary>12 位、去掉易混淆字符；用加密随机数生成，因为它同时兼作组网密钥。</summary>
    private static string GenRoomCode()
    {
        var buf = new char[RoomCodeLength];
        for (var i = 0; i < buf.Length; i++)
            buf[i] = CodeChars[RandomNumberGenerator.GetInt32(CodeChars.Length)];
        return new string(buf);
    }

    private static string GenVirtualIp()
    {
        // 10.x.x.x 内网段，纯展示用；真实地址由核心分配。
        return $"10.{RandomNumberGenerator.GetInt32(1, 255)}.{RandomNumberGenerator.GetInt32(1, 255)}.{RandomNumberGenerator.GetInt32(2, 254)}";
    }

    /// <summary>逐项用 ArgumentList 传参，房间号不会被解析成额外的命令行选项。</summary>
    private void StartCore(string roomCode, string virtualIp)
    {
        StopCore();
        lock (_sync) _coreLog.Clear();

        var core = CorePath;
        if (string.IsNullOrWhiteSpace(core) || _stopped) return;
        // 上面的 StopCore 置了「主动停止」，新核心起来后要复位，否则它意外退出时状态不会更新
        _intentionalStop = false;

        var psi = new ProcessStartInfo
        {
            FileName = core,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("--network-name");
        psi.ArgumentList.Add("taowa-" + roomCode);
        psi.ArgumentList.Add("--network-secret");
        psi.ArgumentList.Add(roomCode);
        psi.ArgumentList.Add("--ip");
        psi.ArgumentList.Add(virtualIp + "/24");

        // 9(b)：登记到全局表，退出时统一 Kill(entireProcessTree)，不会留下 easytier-core。
        var p = ChildProcessRegistry.Start(psi);
        p.OutputDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data)) AppendLog(e.Data);
        };
        p.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data)) AppendLog("[err] " + e.Data);
        };
        p.Exited += (_, _) =>
        {
            // 不能在这里读 p.ExitCode：StopCore 可能已经 Dispose 了句柄（旧实现会抛）。
            AppendLog("[exit] 核心已退出");
            // 只认「当前核心」的退出：换房间时旧进程也会异步触发 Exited。
            bool isCurrent;
            lock (_sync) isCurrent = ReferenceEquals(_process, p);
            if (!isCurrent) return;

            // 主动 Leave / 退出清理时不改状态：那两条路径自己会写好文案，
            // 否则这个异步 Exited 会把「已离开房间」覆盖成「联机断开了」。
            if (!_intentionalStop && State == TaowaState.Connected)
            {
                State = TaowaState.Idle;
                StatusText = "联机断开了，可以重新创建或加入房间。";
            }
            Changed?.Invoke();
        };
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();

        lock (_sync)
        {
            if (_stopped)
            {
                try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch { }
                p.Dispose();
                return;
            }

            _process = p;
        }
    }

    private void StopCore()
    {
        _intentionalStop = true;
        Process? p;
        lock (_sync)
        {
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
        catch
        {
            // 已退出或无法终止；句柄仍要在 finally 里释放
        }
        finally
        {
            try { p.Dispose(); } catch { }
        }
    }
}
