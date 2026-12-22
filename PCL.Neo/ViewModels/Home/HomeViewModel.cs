using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.DependencyInjection;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using PCL.Neo.Core.Service.Game;
using PCL.Neo.Messages;
using PCL.Neo.Services;
using PCL.Neo.ViewModels.Setup;
using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace PCL.Neo.ViewModels.Home;

/// <summary>首页「选择实例」列表里的一项。</summary>
public sealed partial class InstanceItem : ObservableObject
{
    public string Id { get; init; } = "";
    public bool Ready { get; init; }

    /// <summary>加载器 / 原版标签，例如 Fabric / Forge / 原版。</summary>
    public string Kind { get; init; } = "原版";

    /// <summary>给 pclcli 的 --root：含 versions / libraries 的那个 .minecraft。</summary>
    public string Root { get; init; } = "";

    /// <summary>JVM 的 --gameDir：版本隔离 / 多实例布局下可能不同于 Root。</summary>
    public string GameDir { get; init; } = "";

    public string ModsDir { get; init; } = "";

    /// <summary>识别出来的布局，方便用户看出某个实例走的是哪套规则。</summary>
    public string LayoutLabel { get; init; } = "";

    [ObservableProperty] private bool _isSelected;

    public string SubText
    {
        get
        {
            var layout = string.IsNullOrWhiteSpace(LayoutLabel) ? "" : " · " + LayoutLabel;
            return Ready ? Kind + layout : Kind + layout + " · 缺少文件";
        }
    }
}

[MainViewModel(typeof(HomeSubViewModel))]
public partial class HomeViewModel : ViewModelBase, IDisposable
{
    private readonly INavigationService _navigationService;
    private readonly UserService _userService;
    private readonly LauncherSettings _settings;
    private readonly LogService _log;
    private readonly GameBackend _backend = new();

    /// <summary>正在运行的游戏进程（保持引用，避免被 GC 回收句柄）。</summary>
    private Process? _gameProcess;

    /// <summary>一次启动只打开一次日志文件，避免 error / exit / Exited 重复唤起编辑器。</summary>
    private bool _logOpened;

    /// <summary>扫描期间又被要求刷新时记下来，扫完立刻补一次，避免丢掉设置变更。</summary>
    private bool _refreshPending;

    [ObservableProperty] private ViewModelBase? _currentSubViewModel;

    /// <summary>当前玩家名（离线登录时即用户名）。</summary>
    [ObservableProperty] private string _currentUserName = "Player";

    [ObservableProperty] private bool _isPremium;

    public IImage? SkinHeadSource { get; set; }

    // ---------------- 实例列表 ----------------

    public ObservableCollection<InstanceItem> Instances { get; } = [];

    [ObservableProperty] private InstanceItem? _selectedInstance;
    [ObservableProperty] private bool _isInstanceListOpen;
    [ObservableProperty] private bool _isScanning;
    [ObservableProperty] private bool _isLaunching;

    /// <summary>后台启动：游戏拉起后隐藏主窗口，游戏退出再恢复（持久化到设置）。</summary>
    /// <summary>后台启动开关：单一真源是 LauncherSettings，首页不再保留副本，设置页改动即时生效。</summary>
    public bool BackgroundLaunch => _settings.BackgroundLaunch;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    private string _status = "";

    /// <summary>状态行是否有内容（用于隐藏空行）。</summary>
    public bool HasStatus => !string.IsNullOrWhiteSpace(Status);

    /// <summary>列表是否为空（用于显示"还没有版本"提示）。</summary>
    public bool IsEmpty => Instances.Count == 0;

    /// <summary>启动按钮下方的版本行。</summary>
    public string InstanceText => SelectedInstance is null
        ? "未选择版本"
        : SelectedInstance.Ready
            ? SelectedInstance.Id
            : $"{SelectedInstance.Id}（文件不完整）";

    public bool HasInstance => SelectedInstance is not null;

    public string LaunchText => IsLaunching ? "启动中…" : "启动游戏";

    public HomeViewModel(INavigationService navigationService, UserService userService, LauncherSettings settings,
        LogService log)
    {
        _navigationService = navigationService;
        _userService = userService;
        _settings = settings;
        _log = log;

        CurrentUserName = settings.PlayerName;

        // 设置里改了玩家名，首页跟着变
        settings.PropertyChanged += OnSettingsChanged;

        IsActive = true;
    }

    /// <summary>设置变更：只处理首页关心的两项（标题栏玩家名 / 游戏目录）。</summary>
    private void OnSettingsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LauncherSettings.PlayerName)) CurrentUserName = _settings.PlayerName;
        if (e.PropertyName == nameof(LauncherSettings.GameDirectory)) _ = RefreshInstancesAsync();
    }

    /// <summary>
    /// 页面被换掉时由导航服务调用：解掉单例上的强引用订阅。
    /// 不解的话，每次回首页都会留一个活着的旧 ViewModel，它还会写 LastVersionId、重扫磁盘。
    /// </summary>
    public override void Dispose()
    {
        _settings.PropertyChanged -= OnSettingsChanged;
        _gameProcess?.Dispose();
        _gameProcess = null;
        IsActive = false;
    }

    protected override void OnActivated()
    {
        base.OnActivated();

        Messenger.Register<HomeViewModel, NavigationMessage, Guid>(
            this,
            NavigationMessage.Channels.Navigated,
            (_, m) => OnNavigated(m));

        _ = RefreshInstancesAsync();
    }

    private void OnNavigated(NavigationMessage message)
    {
        CurrentSubViewModel = message.NewSubViewModel;
    }

    /// <summary>扫描游戏目录下的已安装版本（进首页时自动刷新一次）。</summary>
    [RelayCommand]
    private async Task RefreshInstancesAsync()
    {
        if (IsScanning)
        {
            // 已经在扫了：记一笔，扫完再补一次（否则改完游戏目录还显示旧列表）
            _refreshPending = true;
            return;
        }

        IsScanning = true;
        try
        {
            var list = await _backend.ListInstalledAsync(_settings.GameDirectory);
            var previous = SelectedInstance?.Id;

            Instances.Clear();
            foreach (var v in list.OrderByDescending(v => v.Id, StringComparer.OrdinalIgnoreCase))
            {
                Instances.Add(new InstanceItem
                {
                    Id = v.Id,
                    Ready = v.Ready,
                    Kind = string.IsNullOrWhiteSpace(v.Kind) ? "原版" : v.Kind,
                    Root = v.Root,
                    GameDir = v.GameDir,
                    ModsDir = v.ModsDir,
                    LayoutLabel = v.LayoutLabel
                });
            }

            // 尽量保留上次的选择（先看当前列表，再看持久化的 LastVersionId），否则选第一个
            var preferred = previous ?? _settings.LastVersionId;
            SelectedInstance = Instances.FirstOrDefault(i => i.Id == preferred) ?? Instances.FirstOrDefault();
            _settings.LastVersionId = SelectedInstance?.Id ?? "";

            OnPropertyChanged(nameof(IsEmpty));
            Status = Instances.Count == 0
                ? "游戏目录里还没有已安装的版本，去「下载」页装一个吧"
                : "";
        }
        catch (Exception ex)
        {
            Status = "";
            UserNotice.Error($"读取版本列表失败：{ex.Message}");
        }
        finally
        {
            IsScanning = false;
            if (_refreshPending)
            {
                _refreshPending = false;
                _ = RefreshInstancesAsync();
            }
        }
    }

    [RelayCommand]
    private void ToggleInstanceList()
    {
        IsInstanceListOpen = !IsInstanceListOpen;
    }

    /// <summary>选中列表里的某个实例（点击后自动收起面板）。</summary>
    [RelayCommand]
    private void PickInstance(InstanceItem? item)
    {
        if (item is null) return;
        SelectedInstance = item;
        IsInstanceListOpen = false;
    }

    /// <summary>启动游戏：走 pclcli launch（拼装参数 + 拉起 Java）。</summary>
    [RelayCommand]
    private async Task LaunchAsync()
    {
        if (IsLaunching) return;

        if (SelectedInstance is null)
        {
            UserNotice.Info("请先选择一个实例（游戏目录里可能还没装版本）");
            IsInstanceListOpen = Instances.Count > 0;
            return;
        }

        if (!SelectedInstance.Ready)
        {
            // 文件不完整 ≠ 文件全没了：给小白一个「联网补全」选项，避免被「重新下载」吓到
            var choice = await UserNotice.AskAsync("版本文件不完整",
                $"{SelectedInstance.Id} 还缺一些启动需要的文件（通常只是资源/依赖没下全）。\n" +
                "可以选择联网补全已有版本，或到「下载」页重新安装。",
                ["补全资源文件（需联网）", "去下载", "关闭"], warn: true);
            if (choice == "去下载")
                await _navigationService.GoToAsync<PCL.Neo.ViewModels.Download.DownloadViewModel>();
            else if (choice == "补全资源文件（需联网）")
                await EnsureAssetsForSelectedAsync();
            return;
        }

        _logOpened = false;
        IsLaunching = true;
        Status = "正在启动…";
        SendLaunchOverlay(LaunchOverlayKind.Loading, "正在启动游戏…");
        try
        {
            var memory = _settings.MaxMemoryMb;
            var result = new TaskCompletionSource<string?>();
            var (server, serverPort) = ResolveAutoJoinServer();

            _log.Info($"启动 {SelectedInstance.Id}：内存 {memory} MB，玩家 " +
                      $"{(string.IsNullOrWhiteSpace(_settings.PlayerName) ? "Player" : _settings.PlayerName)}" +
                      (string.IsNullOrWhiteSpace(_settings.JavaPath) ? "，Java 自动选择" : $"，Java {_settings.JavaPath}") +
                      (server is null ? "" : $"，启动后加入服务器 {server}:{serverPort}"));

            // GPU 偏好（仅 Windows）：给显式指定的 java.exe 标记独显/集显。
            // 自动选 java 时 C# 侧拿不到具体路径，交给 pclcli 自行处理，这里跳过。
            if (_settings.GpuPreference != 0 && !string.IsNullOrWhiteSpace(_settings.JavaPath))
                GpuPreferenceService.Apply(_settings.JavaPath, _settings.GpuPreference, msg => _log.Info(msg));

            // Root 是共享缓存层（versions / libraries / assets），GameDir 才是这个实例自己的 mods / saves。
            var launchRoot = string.IsNullOrWhiteSpace(SelectedInstance.Root)
                ? _settings.GameDirectory
                : SelectedInstance.Root;
            var proc = _backend.Launch(SelectedInstance.Id, launchRoot,
                string.IsNullOrWhiteSpace(_settings.PlayerName) ? "Player" : _settings.PlayerName,
                memory, ev =>
                {
                    // 事件在后台线程回传，统一回到 UI 线程更新
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => HandleLaunchEvent(ev, result));
                }, _settings.UseMirror, _settings.JavaPath, server, serverPort, SelectedInstance.GameDir);

            _gameProcess?.Dispose();
            _gameProcess = proc;

            // 进程退出是明确的终态：若还没收到 started，就说明启动失败，
            // 不能让界面一直停在「启动中」（按钮再也回不来）。
            proc.EnableRaisingEvents = true;
            proc.Exited += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                var code = ExitCodeOf(proc);
                if (!result.Task.IsCompleted)
                    result.TrySetResult($"进程已退出（码 {code}），没有收到启动成功事件");
                IsLaunching = false;
                var launched = result.Task.IsCompleted && result.Task.Result is null;
                if (launched) SendLaunchOverlay(LaunchOverlayKind.Hidden);
                if (code != 0 && launched)
                {
                    _log.Error($"启动器进程退出，返回码 {code}");
                    OpenLaunchLogOnce();
                }
                if (BackgroundLaunch) RestoreMainWindow();
            });

            var done = await Task.WhenAny(result.Task, Task.Delay(TimeSpan.FromSeconds(20)));
            if (done != result.Task)
            {
                // 20 秒还没消息：首次启动要下资源 / 探测 Java，可能更久。
                // 这里只代表「还没结果」，不能当成功——否则会谎报已启动，还会放开按钮重复拉起第二个进程。
                _log.Info("20 秒内未收到启动事件，保持启动中，继续等待事件流");
                return;
            }

            var err = await result.Task;
            if (err is not null)
            {
                Status = "";
                _log.Error($"启动失败：{err}");
                UserNotice.Error($"启动失败：{err}");
                IsLaunching = false;
                OpenLaunchLogOnce();
                return;
            }

            // 已拉起：按钮保持禁用直到游戏退出，避免重复点出第二个进程
            Status = $"游戏运行中（{memory} MB 内存）";
            SendLaunchOverlay(LaunchOverlayKind.Hidden);
        }
        catch (Exception ex)
        {
            Status = "";
            _log.Error($"启动失败：{ex.Message}");
            UserNotice.Error($"启动失败：{ex.Message}");
            IsLaunching = false;
            OpenLaunchLogOnce();
        }
    }

    /// <summary>联网补全当前实例缺失的资源文件（不重下版本本体），完成后刷新实例就绪状态。</summary>
    private async Task EnsureAssetsForSelectedAsync()
    {
        var inst = SelectedInstance;
        if (inst is null) return;
        var root = string.IsNullOrWhiteSpace(inst.Root) ? _settings.GameDirectory : inst.Root;
        UserNotice.Info("开始联网补全资源文件，已完整的文件会自动跳过");
        SendLaunchOverlay(LaunchOverlayKind.Loading, "正在补全资源文件…");
        try
        {
            var ok = await _backend.EnsureAssetsAsync(inst.Id, root, _settings.UseMirror,
                m => Dispatcher.UIThread.Post(() => SendLaunchOverlay(LaunchOverlayKind.Loading, m)));
            if (ok)
            {
                UserNotice.Success("资源文件已补全，可以启动游戏了");
                await RefreshInstancesAsync();
            }
            else UserNotice.Error("补全未完成，请检查网络后重试");
        }
        catch (Exception ex) { UserNotice.Error("补全失败：" + ex.Message); }
        finally { SendLaunchOverlay(LaunchOverlayKind.Hidden); }
    }

    private static void SendLaunchOverlay(LaunchOverlayKind kind, string text = "") =>
        WeakReferenceMessenger.Default.Send(new LaunchOverlayMessage(kind, text));

    private void OpenLaunchLogOnce()
    {
        if (_logOpened) return;
        _logOpened = true;

        // 崩溃分析：读游戏日志，匹配已知崩溃原因，附在错误弹窗里展示。
        // 分析失败不能影响弹窗本身，所以整个包在 try 里。
        var analysis = "";
        try
        {
            var gameDir = SelectedInstance?.GameDir;
            var logs = CrashLogCollector.Collect(gameDir);
            var result = CrashAnalyzer.Analyze(logs);
            analysis = result.FormatText();
            foreach (var f in result.Findings)
                _log.Warn($"崩溃分析：{f.Cause} — {f.Reason}");
        }
        catch (Exception ex)
        {
            _log.Warn($"崩溃分析跳过：{ex.Message}");
        }

        WeakReferenceMessenger.Default.Send(new LaunchOverlayMessage(LaunchOverlayKind.Error)
        {
            CrashAnalysis = analysis
        });
    }

    /// <summary>
    /// 把设置里的「启动后加入服务器」解析成 host + port。
    /// 支持 host、host:port、[IPv6]、[IPv6]:port；不写端口按 25565。
    /// 地址为空、含空白/控制字符或端口非法时不传服务器参数，并在日志里说明。
    /// </summary>
    private (string? Host, int Port) ResolveAutoJoinServer()
    {
        if (!_settings.AutoJoinServer) return (null, 0);
        var raw = (_settings.JoinServerAddress ?? "").Trim();
        if (raw.Length == 0) return (null, 0);

        if (raw.Any(char.IsWhiteSpace) || raw.Any(char.IsControl))
        {
            _log.Warn($"自动加入服务器已跳过：地址含空白或控制字符（{raw}）");
            return (null, 0);
        }

        // [IPv6] / [IPv6]:port
        if (raw[0] == '[')
        {
            var close = raw.IndexOf(']');
            if (close <= 1)
            {
                _log.Warn($"自动加入服务器已跳过：IPv6 地址格式不正确（{raw}）");
                return (null, 0);
            }
            var host = raw[1..close];
            var rest = raw[(close + 1)..];
            if (rest.Length == 0) return (host, 25565);
            if (rest[0] == ':' && int.TryParse(rest[1..], out var p6) && p6 is > 0 and <= 65535)
                return (host, p6);
            _log.Warn($"自动加入服务器已跳过：端口不合法（{raw}）");
            return (null, 0);
        }

        var colon = raw.LastIndexOf(':');
        if (colon < 0) return (raw, 25565);
        if (raw.Count(c => c == ':') > 1)
        {
            _log.Warn($"自动加入服务器已跳过：IPv6 地址请用方括号包起来（{raw}）");
            return (null, 0);
        }
        var tail = raw[(colon + 1)..];
        if (tail.Length == 0) return (raw[..colon], 25565);
        if (int.TryParse(tail, out var port) && port is > 0 and <= 65535)
            return (raw[..colon], port);

        _log.Warn($"自动加入服务器已跳过：端口不合法（{raw}）");
        return (null, 0);
    }

    private static int ExitCodeOf(Process p)
    {
        try
        {
            return p.HasExited ? p.ExitCode : -1;
        }
        catch
        {
            return -1;
        }
    }

    /// <summary>解析 pclcli launch 的 JSON 事件行。</summary>
    private void HandleLaunchEvent(string ev, TaskCompletionSource<string?> result)
    {
        if (ev.StartsWith("LOG "))
        {
            // 游戏标准输出：去掉前缀后进日志面板（游戏自己的 [main/INFO] 已经够可读）
            _log.Info(ev[4..]);
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(ev);
            var kind = doc.RootElement.TryGetProperty("ev", out var k) ? k.GetString() : null;
            switch (kind)
            {
                case "cmd":
                    _log.Info("启动命令：" +
                              (doc.RootElement.TryGetProperty("cmd", out var cmd) ? cmd.GetString() : ""));
                    break;
                case "java":
                    _log.Info("使用 Java：" +
                              (doc.RootElement.TryGetProperty("path", out var jp) ? jp.GetString() : ""));
                    break;
                case "started":
                    Status = "游戏已启动，正在加载…";
                    _log.Info("进程已拉起");
                    result.TrySetResult(null);
                    SendLaunchOverlay(LaunchOverlayKind.Hidden);
                    if (BackgroundLaunch) HideMainWindow();
                    break;
                case "error":
                    var msg = doc.RootElement.TryGetProperty("message", out var m) ? m.GetString() : "未知错误";
                    _log.Error($"启动器报错：{msg}");
                    result.TrySetResult(msg);
                    break;
                case "exit":
                    var code = doc.RootElement.TryGetProperty("code", out var c) ? c.GetInt32() : 0;
                    Status = $"游戏已退出（码 {code}）";
                    if (code != 0) _log.Error($"游戏异常退出，返回码 {code}");
                    else _log.Info($"游戏退出，返回码 {code}");
                    IsLaunching = false;
                    SendLaunchOverlay(LaunchOverlayKind.Hidden);
                    if (code != 0) OpenLaunchLogOnce();
                    break;
            }
        }
        catch (Exception ex)
        {
            // 这段跑在 UI 线程上（Dispatcher.Post 里），抛出去会直接带走整个进程
            _log.Warn($"忽略无法解析的启动事件：{ex.GetType().Name} {ex.Message}（{ev}）");
        }
    }

    /// <summary>
    /// 切换账号：跳到「设置 → 账号」（Id 21，离线玩家名与微软登录都在这一页），
    /// 再发一条定位消息让输入框直接获得焦点，省掉用户自己找。
    /// 导航是异步的，聚焦请求排到 UI 队列的 Loaded 之后，确保设置页已经挂上视觉树。
    /// </summary>
    [RelayCommand]
    private async Task SwitchAccount()
    {
        await _navigationService.GoToAsync<SetupViewModel>();
        Ioc.Default.GetRequiredService<SetupSession>().Category = 21;
        Dispatcher.UIThread.Post(
            () => WeakReferenceMessenger.Default.Send(new FocusPlayerNameMessage()),
            DispatcherPriority.Loaded);
    }

    partial void OnSelectedInstanceChanged(InstanceItem? value)
    {
        foreach (var i in Instances) i.IsSelected = ReferenceEquals(i, value);
        if (value is not null) IsInstanceListOpen = false;
        OnPropertyChanged(nameof(InstanceText));
        OnPropertyChanged(nameof(HasInstance));
        _settings.LastVersionId = value?.Id ?? "";
    }

    // ---------------- 主窗口显隐（后台启动用） ----------------

    private static Avalonia.Controls.Window? MainWindow =>
        (Avalonia.Application.Current?.ApplicationLifetime
            as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.MainWindow;

    private static void HideMainWindow()
    {
        try { MainWindow?.Hide(); } catch { }
    }

    private static void RestoreMainWindow()
    {
        try
        {
            var w = MainWindow;
            if (w is null) return;
            if (!w.IsVisible) w.Show();
            w.WindowState = Avalonia.Controls.WindowState.Normal;
            w.Activate();
        }
        catch { }
    }

    partial void OnIsLaunchingChanged(bool value) => OnPropertyChanged(nameof(LaunchText));
}
