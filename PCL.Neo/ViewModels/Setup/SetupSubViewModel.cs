using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Input.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCL.Neo.Core.Service.Accounts;
using PCL.Neo.Core.Service.Accounts.OAuthService;
using PCL.Neo.Core.Service.Accounts.Storage;
using PCL.Neo.Services;

namespace PCL.Neo.ViewModels.Setup;

/// <summary>探测到的一个 Java 运行时。</summary>
public sealed class JavaEntry
{
    public string Name { get; init; } = "";

    /// <summary>展示用的 JDK 主目录。</summary>
    public string Home { get; init; } = "";

    /// <summary>传给启动命令的 java 可执行文件。</summary>
    public string Executable { get; init; } = "";
}

/// <summary>
/// 设置页右侧内容。左侧分类切换时按 Panel 显示对应面板，
/// 启动选项 / Java / 界面 / 后台设置 / 下载设置 / 开源协议 / 运行日志 都是真实接后端的。
/// 「杂项」已移除：下载源归入「下载设置」，调试桥归入「后台设置」。
/// </summary>
[SubViewModel(typeof(SetupViewModel))]
public partial class SetupSubViewModel : ViewModelBase
{
    private readonly SetupSession _session;
    private readonly StorageService _storage;
    private readonly LogService _log;
    private readonly TaowaService _taowa;
    private readonly DownloadManager _downloads;
    private readonly DebugBridgeService _debugBridge;
    private readonly MicrosoftLoginService _msLogin;
    private readonly NotifyService _notify;
    private readonly IAccountService _accounts;
    private readonly GameBackend _backend = new();

    /// <summary>缓存 Settings.PropertyChanged 的处理器，便于 Dispose 时精准解绑（匿名方法无法直接 -=）。</summary>
    private readonly System.ComponentModel.PropertyChangedEventHandler _onSettingsChanged;

    /// <summary>正在探测 Java（防止连点「重新检测」并发跑好几次、互相清空列表）。</summary>
    private bool _javaDetecting;

    /// <summary>程序化改 SelectedJava 时置位：此时不要把 null 写回设置。</summary>
    private bool _suppressJavaWriteBack;

    public LauncherSettings Settings { get; }

    /// <summary>GPU 偏好只在 Windows 有意义，其余平台隐藏该卡片。</summary>
    public bool IsWindows => OperatingSystem.IsWindows();

    // ---------------- 微软账号（设备码登录） ----------------
    public bool IsAccount => Panel == 21;
    public string MsCurrentAccount => string.IsNullOrWhiteSpace(_msLogin.CurrentAccountName)
        ? "当前未登录微软账号" : "当前账号：" + _msLogin.CurrentAccountName;
    public string MsUserCode => _msLogin.UserCode;
    public string MsVerificationUri => _msLogin.VerificationUri;
    public string MsLoginStatus => _msLogin.StatusText;
    public bool MsIsLogging => _msLogin.IsLogging;
    public bool MsHasUserCode => !string.IsNullOrWhiteSpace(_msLogin.UserCode);
    /// <summary>有状态文本就一直显示状态卡（含失败原因），不再随 IsLogging 一起消失。</summary>
    public bool MsHasStatus => _msLogin.HasStatus;

    private void OnMsLoginStateChanged()
    {
        OnPropertyChanged(nameof(MsCurrentAccount));
        OnPropertyChanged(nameof(MsUserCode));
        OnPropertyChanged(nameof(MsVerificationUri));
        OnPropertyChanged(nameof(MsLoginStatus));
        OnPropertyChanged(nameof(MsIsLogging));
        OnPropertyChanged(nameof(MsHasUserCode));
        OnPropertyChanged(nameof(MsHasStatus));
    }

    [ObservableProperty] private string _msClientId = "";

    [RelayCommand]
    private void SaveMsClientId()
    {
        if (string.IsNullOrWhiteSpace(MsClientId))
        { UserNotice.Warn("请先填写 Microsoft OAuth client_id"); return; }
        OAuthData.FormUrlReqData.SetClientId(MsClientId);
        UserNotice.Success("Microsoft client_id 已保存");
        Ext("已保存 Microsoft OAuth client_id");
    }

    [RelayCommand]
    private void StartMsLogin() => _msLogin.StartLogin(msg => _log.Info(msg));

    [RelayCommand]
    private async Task OpenMicrosoftVerifyUrlAsync()
    {
        if (string.IsNullOrWhiteSpace(MsVerificationUri)) return;
        MicrosoftLoginService.OpenVerificationUri(MsVerificationUri);
        await Task.CompletedTask;
    }

    public ObservableCollection<JavaEntry> Javas { get; } = [];

    /// <summary>运行日志面板的数据源（与 LogService 共享同一集合）。</summary>
    public ObservableCollection<LogLine> LogLines => _log.Lines;

    [ObservableProperty] private int _panel;
    [ObservableProperty] private string _javaStatus = "尚未检测";
    [ObservableProperty] private JavaEntry? _selectedJava;

    public SetupSubViewModel(SetupSession session, LauncherSettings settings, StorageService storage,
        LogService log, TaowaService taowa, DownloadManager downloads, DebugBridgeService debugBridge,
        MicrosoftLoginService msLogin, NotifyService notify, IAccountService accounts)
    {
        _accounts = accounts;
        _session = session;
        Settings = settings;
        _storage = storage;
        _log = log;
        _taowa = taowa;
        _downloads = downloads;
        _debugBridge = debugBridge;
        _msLogin = msLogin;
        _notify = notify;
        _msLogin.StateChanged += OnMsLoginStateChanged;
        _ = _msLogin.RefreshCurrentAccountAsync();
        _panel = session.Category < 0 ? 0 : session.Category;

        // 设置项被别处改动时同步刷新展示
        _onSettingsChanged = (_, e) =>
        {
            OnPropertyChanged(nameof(MaxMemoryMb));
            OnPropertyChanged(nameof(MemoryText));
            OnPropertyChanged(nameof(MemoryHint));
            OnPropertyChanged(nameof(GameDirectory));
            OnPropertyChanged(nameof(GameDirectoryHint));
            OnPropertyChanged(nameof(JavaPathText));
            OnPropertyChanged(nameof(PlayerName));
            OnPropertyChanged(nameof(AutoJoinHint));
            OnPropertyChanged(nameof(MaxConcurrentDownloads));
            OnPropertyChanged(nameof(ConcurrencyText));
            OnPropertyChanged(nameof(ConcurrencyHint));
            OnPropertyChanged(nameof(BackgroundDownloadStatus));
            // 3(b)：外观项可能被「恢复默认」或别处改动，代理属性要同步刷新
            OnPropertyChanged(nameof(ThemeHue));
            OnPropertyChanged(nameof(ThemeHueText));
            OnPropertyChanged(nameof(AccentColorHex));
            OnPropertyChanged(nameof(AccentPreview));
            OnPropertyChanged(nameof(BackgroundColorHex));
            OnPropertyChanged(nameof(FontFamilyName));
            OnPropertyChanged(nameof(FontSizeScale));
            OnPropertyChanged(nameof(FontSizeScaleText));
            OnPropertyChanged(nameof(EnablePageAnimation));
            if (e.PropertyName == nameof(LauncherSettings.JavaPath)) SyncSelectedJava();
            if (e.PropertyName == nameof(LauncherSettings.EnableDebugBridge))
                OnPropertyChanged(nameof(ServiceStatusText));
        };
        Settings.PropertyChanged += _onSettingsChanged;

        // A 批次补完：状态文本不再只在切页时算一次，队列 / 陶瓦服务一有变化就刷新。
        _downloads.Changed += OnDownloadsChanged;
        _taowa.Changed += OnTaowaChanged;
        _session.Changed += OnSessionChanged;
        IsActive = true;
        if (_panel == 4) _ = RefreshAboutAsync();
    }

    /// <summary>DownloadManager 可能从后台线程广播，统一切回 UI 线程再通知绑定。</summary>
    private void OnDownloadsChanged() => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
        OnPropertyChanged(nameof(BackgroundDownloadStatus));
        OnPropertyChanged(nameof(ConcurrencyHint));
    });

    private void OnTaowaChanged() => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        OnPropertyChanged(nameof(ServiceStatusText)));

    private void OnSessionChanged(int category)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            Panel = category;
            OnPropertyChanged(nameof(HeaderText));
            OnPropertyChanged(nameof(IsLaunch));
            OnPropertyChanged(nameof(IsJava));
            OnPropertyChanged(nameof(IsUi));
            OnPropertyChanged(nameof(IsBackground));
            OnPropertyChanged(nameof(IsDownloadSettings));
            OnPropertyChanged(nameof(IsLicense));
            OnPropertyChanged(nameof(IsLog));
            OnPropertyChanged(nameof(IsAccount));
            OnPropertyChanged(nameof(IsUpdate));
            OnPropertyChanged(nameof(IsFeedback));
            OnPropertyChanged(nameof(IsExtensions));
            OnPropertyChanged(nameof(IsInfo));
            OnPropertyChanged(nameof(ServiceStatusText));
            OnPropertyChanged(nameof(BackgroundDownloadStatus));
            OnPropertyChanged(nameof(InfoTitle));
            OnPropertyChanged(nameof(InfoBody));
            OnMsLoginStateChanged();
            if (category == 4) _ = RefreshAboutAsync();
        });
    }

    // ---------------- 3(b) 外观自定义：代理到 LauncherSettings 单一真源 ----------------

    /// <summary>色相滑块用 double，落盘仍是 int。</summary>
    public double ThemeHue
    {
        get => Settings.ThemeHue;
        set
        {
            var v = (int)Math.Round(Math.Clamp(value, 0, 360));
            if (v == Settings.ThemeHue) return;
            Settings.ThemeHue = v;
            // 用户手动调色相时，清掉手写 HEX 覆盖，否则滑块看起来没反应
            if (!string.IsNullOrWhiteSpace(Settings.AccentColorHex)) Settings.AccentColorHex = string.Empty;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ThemeHueText));
            OnPropertyChanged(nameof(AccentPreview));
        }
    }

    public string ThemeHueText => $"色相 {Settings.ThemeHue}°";

    /// <summary>方便快速选色的预设（名称 → 色相）。</summary>
    public string[] HuePresets { get; } =
        ["PCL2 蓝 · 214", "靛紫 · 260", "青绿 · 175", "草绿 · 120", "暖橙 · 30", "玫红 · 340"];

    /// <summary>解析预设项里的色相数字。</summary>
    [RelayCommand]
    private void ApplyHuePreset(string? preset)
    {
        var space = preset?.LastIndexOf('·') ?? -1;
        if (space < 0 || !int.TryParse(preset![(space + 1)..].Trim(), out var hue)) return;
        ThemeHue = hue;
    }

    public string AccentColorHex
    {
        get => Settings.AccentColorHex;
        set
        {
            Settings.AccentColorHex = value?.Trim() ?? string.Empty;
            OnPropertyChanged();
            OnPropertyChanged(nameof(AccentPreview));
        }
    }

    public string BackgroundColorHex
    {
        get => Settings.BackgroundColorHex;
        set
        {
            Settings.BackgroundColorHex = value?.Trim() ?? string.Empty;
            OnPropertyChanged();
        }
    }

    /// <summary>顶栏预览色：HEX 优先，否则按色相生成（与 ThemeHelper 同规则）。</summary>
    public Avalonia.Media.IBrush AccentPreview
    {
        get
        {
            var hex = Settings.AccentColorHex.Trim();
            if (hex.StartsWith('#')) hex = hex[1..];
            if (hex.Length == 6 &&
                byte.TryParse(hex[..2], System.Globalization.NumberStyles.HexNumber, null, out var r) &&
                byte.TryParse(hex[2..4], System.Globalization.NumberStyles.HexNumber, null, out var g) &&
                byte.TryParse(hex[4..6], System.Globalization.NumberStyles.HexNumber, null, out var b))
                return new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(r, g, b));

            // 默认色相用 ThemeHelper 的精确 PCL2 蓝，保证预览块与顶栏完全同色
            var c = Settings.ThemeHue == Helpers.ThemeHelper.DefaultHue
                ? Helpers.ThemeHelper.DefaultAccent
                : (Avalonia.Media.Color)PCL.Neo.Models.MyColor.FromHsl2(Settings.ThemeHue, 65, 55);
            return new Avalonia.Media.SolidColorBrush(c);
        }
    }

    /// <summary>常用字体下拉；留空 = 系统默认，也可以直接输入任意字体名。</summary>
    public string[] FontOptions { get; } =
    [
        "", "PingFang SC", "Microsoft YaHei", "Noto Sans CJK SC", "Helvetica Neue",
        "Menlo,Consolas,monospace", "avares://PCL.Neo/Assets/Font.ttf#PCL English"
    ];

    public string FontFamilyName
    {
        get => Settings.FontFamilyName;
        set
        {
            Settings.FontFamilyName = value?.Trim() ?? string.Empty;
            OnPropertyChanged();
        }
    }

    /// <summary>字体预设按钮；空串代表系统默认字体。</summary>
    [RelayCommand]
    private void ApplyFontPreset(string? font) => FontFamilyName = font ?? string.Empty;

    public double FontSizeScale
    {
        get => Settings.FontSizeScale;
        set
        {
            var v = Math.Round(Math.Clamp(value, 0.8, 1.4), 1);
            if (Math.Abs(v - Settings.FontSizeScale) < 0.001) return;
            Settings.FontSizeScale = v;
            OnPropertyChanged();
            OnPropertyChanged(nameof(FontSizeScaleText));
        }
    }

    public string FontSizeScaleText => $"{Settings.FontSizeScale:0.0}×";

    public bool EnablePageAnimation
    {
        get => Settings.EnablePageAnimation;
        set
        {
            if (value == Settings.EnablePageAnimation) return;
            Settings.EnablePageAnimation = value;
            OnPropertyChanged();
        }
    }

    /// <summary>一键回到 PCL2 蓝 + 默认字体 / 字号 / 动画。</summary>
    [RelayCommand]
    private void ResetAppearance()
    {
        Settings.ThemeHue = 214;
        Settings.AccentColorHex = string.Empty;
        Settings.BackgroundColorHex = string.Empty;
        Settings.FontFamilyName = string.Empty;
        Settings.FontSizeScale = 1.0;
        Settings.EnablePageAnimation = true;
        Settings.EnableAnimation = true;
        _log.Info("外观已恢复默认（PCL2 蓝）");
    }

    public bool IsLaunch => Panel == 0;
    public bool IsJava => Panel == 9;
    public bool IsUi => Panel == 1;
    public bool IsBackground => Panel == 12;
    public bool IsDownloadSettings => Panel == 13;
    public bool IsLicense => Panel == 14;
    public bool IsLog => Panel == 5;
    public bool IsUpdate => Panel == 8;
    public bool IsFeedback => Panel == 6;
    public bool IsExtensions => Panel == 22;
    public bool IsInfo => !IsLaunch && !IsJava && !IsUi && !IsBackground && !IsDownloadSettings && !IsLicense && !IsLog && !IsAccount && !IsUpdate && !IsFeedback && !IsExtensions;

    // ---------------- 检查更新（自动更新唯一入口，已合并扩展功能里的重复项） ----------------
    [ObservableProperty] private string _updateStatus = $"当前版本 {UpdateCheckService.CurrentVersion}，点「检查更新」查看是否有新版本。";

    [ObservableProperty] private bool _hasUpdate;

    private UpdateCheckResult? _lastUpdateResult;

    [RelayCommand]
    private async Task CheckUpdateAsync()
    {
        UpdateStatus = "正在检查更新…";
        var result = await UpdateCheckService.CheckAsync();
        _lastUpdateResult = result;
        HasUpdate = result.HasUpdate;
        UpdateStatus = result.Message;
        _log.Info($"检查更新：{result.Message}");
        if (result.HasUpdate) _notify.Warning($"发现新版本 {result.LatestVersion}");
        else _notify.Success("已是最新版本");
    }

    [RelayCommand]
    private void OpenUpdateRelease()
    {
        if (!UpdateCheckService.OpenUrl(UpdateCheckService.ReleasePageUrl))
        {
            UpdateStatus = "";
            _notify.Error("打开发布页失败，请检查网络或默认浏览器设置");
        }
    }

    /// <summary>一键更新：下载更新包 → 写更新数据 → 拉起替换脚本 → APP 退出后自动替换重启。</summary>
    [RelayCommand]
    private async Task ApplyUpdateAsync()
    {
        var check = _lastUpdateResult ?? await UpdateCheckService.CheckAsync();
        if (!check.HasUpdate)
        {
            UserNotice.Success("已是最新版本，无需更新");
            return;
        }
        UpdateStatus = "正在下载更新包…";
        var (ok, message, file) = await UpdateCheckService.DownloadAsync(check);
        if (!ok)
        {
            UpdateStatus = message;
            _notify.Error(message);
            return;
        }
        var applied = UpdateCheckService.ApplyUpdateAndExit(file);
        UpdateStatus = applied.Message;
        if (applied.Ok) UserNotice.Success(applied.Message);
        else _notify.Error(applied.Message);
    }

    // ---------------- 反馈 ----------------
    [ObservableProperty] private string _feedbackStatus = "选择一种反馈方式，环境信息会一并带上，方便定位问题。";

    [RelayCommand]
    private void OpenFeedbackIssue()
    {
        if (FeedbackService.OpenIssuePage())
            FeedbackStatus = "已在浏览器打开新建 Issue 页面（已预填环境信息）。";
        else
        {
            FeedbackStatus = "";
            _notify.Error("打开反馈页失败，请检查网络或默认浏览器设置");
        }
    }

    [RelayCommand]
    private async Task CopyFeedbackInfoAsync()
    {
        var text = FeedbackService.EnvironmentInfo() + "\n最近日志：\n" + FeedbackService.RecentLogText();
        var copied = await FeedbackService.CopyToClipboardAsync(text);
        FeedbackStatus = copied
            ? "环境信息与最近日志已复制到剪贴板。"
            : "复制失败，可改用「打开日志文件」手动复制。";
        if (copied) _notify.Success("环境信息与日志已复制");
        else _notify.Error("复制失败，请手动打开日志");
    }

    [RelayCommand]
    private void OpenFeedbackLog()
    {
        if (FeedbackService.OpenLogFile())
            FeedbackStatus = "已打开日志文件。";
        else
        {
            FeedbackStatus = "";
            _notify.Warning("日志文件尚未生成或无法打开");
        }
    }

    // ---------------- 扩展功能：7 项新能力的统一入口 ----------------
    [ObservableProperty] private string _extStatus = "选择一个功能开始使用。";
    [ObservableProperty] private string _yggServerUrl = "https://";
    [ObservableProperty] private string _yggUsername = "";
    [ObservableProperty] private string _yggPassword = "";
    [ObservableProperty] private string _skinPath = "";
    [ObservableProperty] private string _capePath = "";
    [ObservableProperty] private string _serverName = "";
    [ObservableProperty] private string _serverIp = "";
    [ObservableProperty] private ServerEntry? _selectedServer;
    public ObservableCollection<string> InstanceDetails { get; } = [];
    public ObservableCollection<ModUpdateItem> ModUpdates { get; } = [];
    public ObservableCollection<ServerEntry> Servers { get; } = [];

    private GameInstance? CurrentInstance() =>
        GameDirectoryResolver.Resolve(Settings.GameDirectory).Instances.FirstOrDefault();

    private void Ext(string text)
    {
        ExtStatus = text;
        _log.Info("[扩展功能] " + text);
    }

    // 1. 全套实例管理
    [RelayCommand]
    private async Task ExtInspectInstanceAsync()
    {
        var inst = CurrentInstance();
        if (inst is null) { UserNotice.Error("游戏目录里还没有实例"); return; }
        InstanceDetails.Clear();
        InstanceDetails.Add(InstanceDetailService.Summary(inst));
        foreach (var category in InstanceDetailService.Categories)
        {
            var items = InstanceDetailService.List(inst, category);
            if (items.Count > 0) InstanceDetails.Add($"{category}：{items.Count} 项，第一项 {items[0].Name}");
        }
        var choice = await UserNotice.AskAsync("实例详情", string.Join("\n", InstanceDetails),
            ["打开实例目录", "关闭"]);
        if (choice == "打开实例目录") InstanceDetailService.Open(inst.GameDir);
        Ext($"已扫描实例 {inst.Id}：{InstanceDetailService.Summary(inst)}");
    }

    [RelayCommand]
    private void ExtBackupSave()
    {
        var inst = CurrentInstance();
        if (inst is null) { UserNotice.Error("游戏目录里还没有实例"); return; }
        var save = InstanceDetailService.List(inst, "saves").FirstOrDefault(e => e.Kind == "目录");
        if (save is null) { UserNotice.Warn("这个实例还没有存档可备份"); return; }
        var dest = InstanceDetailService.BackupSave(inst, save.Path);
        UserNotice.Success("存档已备份：" + Path.GetFileName(dest));
        Ext("已备份存档 " + save.Name);
    }

    // 2. 整合包导入导出
    [RelayCommand]
    private async Task ExtImportModpackAsync()
    {
        var path = await _storage.SelectFile("选择整合包（.mrpack / .zip）");
        if (string.IsNullOrWhiteSpace(path)) return;
        var inst = CurrentInstance();
        if (inst is null) { UserNotice.Error("请先在设置里配置游戏目录并装一个版本"); return; }
        try
        {
            var info = ModpackService.Inspect(path);
            Ext($"正在导入 {info.Format}「{info.Name}」…");
            var result = await ModpackService.ImportAsync(path, inst, s => ExtStatus = s);
            if (result.Ok) UserNotice.Success(result.Message);
            else UserNotice.Error(result.Message);
            Ext(result.Message);
        }
        catch (Exception ex) { UserNotice.Error("整合包导入失败：" + ex.Message); }
    }

    [RelayCommand]
    private async Task ExtExportModpackAsync()
    {
        var inst = CurrentInstance();
        if (inst is null) { UserNotice.Error("游戏目录里还没有实例"); return; }
        var dest = await _storage.SaveFile("导出整合包", inst.Id + "-modpack", "zip");
        if (string.IsNullOrWhiteSpace(dest)) return;
        ModpackService.Export(inst, dest);
        UserNotice.Success("整合包已导出");
        Ext("已导出到 " + dest);
    }

    // 3. 第三方 / 外置登录
    [RelayCommand]
    private async Task ExtYggdrasilLoginAsync()
    {
        if (string.IsNullOrWhiteSpace(YggUsername) || string.IsNullOrWhiteSpace(YggPassword))
        { UserNotice.Warn("请填写外置登录的用户名和密码"); return; }
        try
        {
            Ext("正在验证外置登录账号…");
            var acc = await _accounts.ValidateYggdrasilAccountAsync(YggServerUrl.Trim(), YggUsername.Trim(), YggPassword);
            await _accounts.SaveAccountAsync(acc);
            await _accounts.SetSelectedAccountAsync(acc.Uuid);
            YggPassword = "";
            UserNotice.Success($"外置登录成功：{acc.GetDisplayName()}");
            Ext($"外置登录成功：{acc.GetDisplayName()}（{acc.ServerName}）");
        }
        catch (Exception ex) { UserNotice.Error("外置登录失败：" + ex.Message); Ext("外置登录失败：" + ex.Message); }
    }

    // 4. 模组批量更新
    [RelayCommand]
    private async Task ExtCheckModUpdatesAsync()
    {
        var inst = CurrentInstance();
        if (inst is null) { UserNotice.Error("游戏目录里还没有实例"); return; }
        Ext("正在检查模组更新…");
        var items = await ModUpdateService.CheckAsync(inst.GameDir, null, null, s => ExtStatus = s);
        ModUpdates.Clear();
        foreach (var i in items) ModUpdates.Add(i);
        UserNotice.Info(items.Count == 0 ? "模组都是最新的" : $"发现 {items.Count} 个可更新模组");
        Ext($"发现 {items.Count} 个可更新模组");
    }

    [RelayCommand]
    private async Task ExtApplyModUpdatesAsync()
    {
        if (ModUpdates.Count == 0) { await ExtCheckModUpdatesAsync(); return; }
        var inst = CurrentInstance();
        if (inst is null) return;
        var n = await ModUpdateService.ApplyAsync(ModUpdates.ToList(), s => ExtStatus = s);
        UserNotice.Success($"已更新 {n} 个模组，旧文件在 mods/.o4-backup");
        Ext($"已更新 {n} 个模组");
        ModUpdates.Clear();
    }

    [RelayCommand]
    private void ExtUndoModUpdates()
    {
        var inst = CurrentInstance();
        if (inst is null) return;
        var n = ModUpdateService.Undo(inst.GameDir);
        UserNotice.Info(n > 0 ? $"已撤回 {n} 个模组" : "没有可撤回的备份");
        Ext($"已撤回 {n} 个模组");
    }

    // 5. 皮肤披风 3D 预览
    [RelayCommand]
    private async Task ExtPickSkinAsync()
    {
        var path = await _storage.SelectFile("选择皮肤 PNG");
        if (string.IsNullOrWhiteSpace(path)) return;
        SkinPath = SkinCapeService.SetLocalSkin(path);
        UserNotice.Success("皮肤已载入预览");
        Ext("皮肤预览已更新");
    }

    [RelayCommand]
    private async Task ExtPickCapeAsync()
    {
        var path = await _storage.SelectFile("选择披风 PNG");
        if (string.IsNullOrWhiteSpace(path)) return;
        CapePath = SkinCapeService.SetLocalCape(path);
        UserNotice.Success("披风已载入预览");
        Ext("披风预览已更新");
    }

    [RelayCommand]
    private async Task ExtUploadSkinAsync()
    {
        var accounts = await _accounts.GetAllAccountsAsync();
        var msa = accounts.OfType<MsaAccount>().FirstOrDefault();
        if (msa is null) { UserNotice.Warn("需要先登录微软正版账号"); return; }
        var path = await _storage.SelectFile("选择要上传的皮肤 PNG");
        if (string.IsNullOrWhiteSpace(path)) return;
        var (ok, msg) = await SkinCapeService.UploadSkinAsync(msa, path);
        if (ok) UserNotice.Success(msg); else UserNotice.Error(msg);
        Ext(msg);
    }

    // 6. 服务器列表
    [RelayCommand]
    private void ExtRefreshServers()
    {
        var inst = CurrentInstance();
        if (inst is null) { UserNotice.Error("游戏目录里还没有实例"); return; }
        Servers.Clear();
        foreach (var s in ServerListService.Load(inst)) Servers.Add(s);
        Ext($"servers.dat 中有 {Servers.Count} 个服务器");
    }

    [RelayCommand]
    private void ExtAddServer()
    {
        var inst = CurrentInstance();
        if (inst is null) { UserNotice.Error("游戏目录里还没有实例"); return; }
        if (string.IsNullOrWhiteSpace(ServerIp)) { UserNotice.Warn("请填服务器地址"); return; }
        var list = ServerListService.Add(inst, new ServerEntry(
            string.IsNullOrWhiteSpace(ServerName) ? ServerIp : ServerName, ServerIp));
        Servers.Clear(); foreach (var s in list) Servers.Add(s);
        UserNotice.Success("服务器已写入 servers.dat");
        Ext("已添加服务器 " + ServerIp);
    }

    [RelayCommand]
    private void ExtRemoveServer(string? ip)
    {
        var inst = CurrentInstance();
        if (inst is null || string.IsNullOrWhiteSpace(ip)) return;
        var list = ServerListService.Remove(inst, ip);
        Servers.Clear(); foreach (var s in list) Servers.Add(s);
        Ext("已移除服务器 " + ip);
    }

    // 7. 自动更新：统一走侧栏「检查更新」页的 ApplyUpdate（下载→写数据→退出→脚本替换）
    [RelayCommand]
    private async Task ExtDownloadUpdateAsync()
    {
        Ext("自动更新已合并到侧栏「检查更新」，正在跳转…");
        await CheckUpdateAsync();
        if (HasUpdate) await ApplyUpdateAsync();
        else UserNotice.Success("已是最新版本，无需更新");
    }

    // ---------------- 开源协议：内嵌原文，单文件发布后依然可见 ----------------

    public string PclGuideText => OpenSourceLicenses.PclGuide;
    public string CoreMitText => OpenSourceLicenses.CoreMit;
    public string ThirdPartyText => OpenSourceLicenses.ThirdParty;
    public string ServiceNoteText => OpenSourceLicenses.ServiceNote;

    // ---------------- 后台设置：状态与操作 ----------------

    /// <summary>后台服务状态摘要（陶瓦核心 + 实时联机状态 + 调试桥），与联机页共享同一个 TaowaService 单例。</summary>
    public string ServiceStatusText
    {
        get
        {
            var core = string.IsNullOrEmpty(_taowa.CorePath) ? "缺失（请确认安装包完整）" : "已内置就绪";
            var taowa = _taowa.State switch
            {
                TaowaState.Connected => $"已连接（房间 {_taowa.RoomCode}）",
                TaowaState.Connecting => "连接中",
                TaowaState.Error => "异常",
                TaowaState.NotConfigured => "未就绪",
                _ => "待机"
            };
            var bridge = !Settings.EnableDebugBridge ? "已关闭"
                : _debugBridge.IsRunning ? $"运行中（{_debugBridge.Url}）"
                : "开关已开，但服务未运行（端口被占用或组件缺失，见运行日志）";
            return $"陶瓦联机核心：{core}　｜　联机状态：{taowa}　｜　网络端口调试桥：{bridge}";
        }
    }

    /// <summary>网络端口调试桥本地地址（仅回环，pclmcp 默认端口）。</summary>
    public string DebugUrl => "http://127.0.0.1:7322";

    /// <summary>后台下载队列状态（只读）。随 DownloadManager.Changed 实时刷新。</summary>
    public string BackgroundDownloadStatus
    {
        get
        {
            var active = _downloads.ActiveCount;
            var done = _downloads.Items.Count(i => i.State is BgDownloadState.Completed);
            return active == 0
                ? $"当前没有进行中的后台下载任务（已完成 {done} 条记录，可在此清理）。"
                : $"当前有 {active} 个任务进行中（同时最多 {_downloads.MaxConcurrentDownloads} 个），可在「下载 → 下载管理」查看进度。";
        }
    }

    /// <summary>下载设置：同时下载数。Slider 需要 double，落盘仍按 int 存。</summary>
    public double MaxConcurrentDownloads
    {
        get => Settings.MaxConcurrentDownloads;
        set
        {
            var v = (int)Math.Round(Math.Clamp(value, 1, 8));
            if (v == Settings.MaxConcurrentDownloads) return;
            Settings.MaxConcurrentDownloads = v;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ConcurrencyText));
            OnPropertyChanged(nameof(ConcurrencyHint));
            OnPropertyChanged(nameof(BackgroundDownloadStatus));
        }
    }

    public string ConcurrencyText => $"{Settings.MaxConcurrentDownloads} 个";

    public string ConcurrencyHint =>
        $"同时最多 {Settings.MaxConcurrentDownloads} 个任务在下载；改完立刻生效，排队中的任务也会跟着调整。" +
        "数值越大占带宽越多，网络不稳时调小反而更顺。";

    /// <summary>清空已结束的后台下载记录（真实操作，不是占位开关）。</summary>
    [RelayCommand]
    private void ClearFinishedDownloads()
    {
        _downloads.ClearFinished();
        OnPropertyChanged(nameof(BackgroundDownloadStatus));
        _log.Info("已清理已完成的后台下载记录");
    }

    /// <summary>Slider 绑定需要 double，落盘仍按 int 存。</summary>
    public double MaxMemoryMb
    {
        get => Settings.MaxMemoryMb;
        set
        {
            var v = (int)Math.Round(value);
            if (v == Settings.MaxMemoryMb) return;
            Settings.MaxMemoryMb = v;
            OnPropertyChanged();
            OnPropertyChanged(nameof(MemoryText));
            OnPropertyChanged(nameof(MemoryHint));
        }
    }

    public string MemoryText => $"{Settings.MaxMemoryMb} MB";

    public string MemoryHint => Settings.MaxMemoryMb switch
    {
        < 2048 => "偏小：只够跑原版，加模组容易卡顿。",
        < 6144 => "推荐区间：原版 / 轻量整合包。",
        < 10240 => "大内存：适合大型整合包。",
        _ => "极大内存：请确认机器实际可用内存足够。"
    };

    public string GameDirectory
    {
        get => Settings.GameDirectory;
        set
        {
            Settings.GameDirectory = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(GameDirectoryHint));
        }
    }

    /// <summary>
    /// 游戏目录识别结果：布局类型、实例数量与共享 .minecraft 位置。
    /// 用户换目录后能立刻看出是否被正确识别，而不是只看到「文件不完整」。
    /// </summary>
    public string GameDirectoryHint
    {
        get
        {
            var s = GameDirectoryResolver.Resolve(Settings.GameDirectory);
            return s.Layout is GameDirectoryLayout.Missing or GameDirectoryLayout.Empty
                ? s.Description
                : $"{s.Description}\n共享目录：{s.SharedRoot}";
        }
    }

    /// <summary>离线玩家名（进游戏后的用户名）。</summary>
    public string PlayerName
    {
        get => Settings.PlayerName;
        set
        {
            var v = string.IsNullOrWhiteSpace(value) ? "Player" : value.Trim();
            if (v == Settings.PlayerName) return;
            Settings.PlayerName = v;
            OnPropertyChanged();
        }
    }

    /// <summary>启动后加入服务器的当前生效说明（地址为空时如实提示不会生效）。</summary>
    public string AutoJoinHint => Settings.AutoJoinServer && !string.IsNullOrWhiteSpace(Settings.JoinServerAddress)
        ? $"启动游戏后会自动连接到 {Settings.JoinServerAddress.Trim()}；没写端口时按 25565 处理。"
        : "开关已打开但地址为空白时不会生效；关闭后启动器不会向游戏传任何服务器参数。";

    /// <summary>当前生效的 Java（空表示自动选择）。</summary>
    public string JavaPathText => string.IsNullOrWhiteSpace(Settings.JavaPath)
        ? "自动选择（按版本要求挑最合适的 JDK）"
        : Settings.JavaPath;

    /// <summary>日志文件路径（面板底部展示）。</summary>
    public string LogFilePath => LogService.LogFile;

    public string HeaderText => Panel switch
    {
        0 => "启动选项",
        9 => "Java 与内存",
        21 => "账号",
        1 => "界面",
        11 => "语言",
        12 => "后台设置",
        13 => "下载设置",
        4 => "关于与鸣谢",
        14 => "开源协议",
        8 => "检查更新",
        6 => "反馈",
        22 => "扩展功能",
        5 => "运行日志",
        _ => "设置"
    };

    public string InfoTitle => HeaderText;

    public string InfoBody => Panel switch
    {
        11 => "界面语言由系统语言自动决定，暂只提供简体中文。",
        4 => _aboutText,
        _ => "该设置项尚未接入。"
    };

    private string _aboutText = "正在读取…";
    private bool _aboutLoading;

    /// <summary>全盘扫描与 C ABI 探测放后台，绑定 getter 只读缓存，避免点开关于页直接卡死。</summary>
    private async Task RefreshAboutAsync()
    {
        if (_aboutLoading) return;
        _aboutLoading = true;
        _aboutText = "正在读取…";
        OnPropertyChanged(nameof(InfoBody));
        try
        {
            _aboutText = await Task.Run(BuildAboutText);
        }
        catch (Exception ex)
        {
            _aboutText = "读取关于信息失败：" + ex.Message;
        }
        finally
        {
            _aboutLoading = false;
            OnPropertyChanged(nameof(InfoBody));
        }
    }

    /// <summary>关于：版本 / 运行时 / 核心，都是运行时读出来的真实值。</summary>
    private string BuildAboutText()
    {
        var asm = typeof(SetupSubViewModel).Assembly.GetName();
        var ver = asm.Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.0.0";
        var abi = PclNativeBridge.Probe();
        var layout = GameDirectoryResolver.Resolve(Settings.GameDirectory);
        return "O4 桌面版（Avalonia 跨平台分支）\n" +
               $"版本 {ver} · .NET {Environment.Version} · {RuntimeInfo}\n" +
               $"下载与实例解析由本工程自带的 C++ 核心执行：\n{_backend.CliPath}\n" +
               $"C++ 核心 C ABI：{abi.Message}\n" +
               $"游戏目录：{Settings.GameDirectory}\n" +
               $"目录布局：{layout.Description}\n\n" +
               "鸣谢 / Credits：\n" +
               "· 陶瓦联机基于开源项目 EasyTier（虚拟局域网，github.com/EasyTier/EasyTier）构建，\n" +
               "  感谢 EasyTier 及其贡献者提供的异地组网能力。\n" +
               "· 版本与模组数据来自 Modrinth 与官方 Mojang / BMCLAPI 镜像。\n" +
               "· 启动器 UI 基于 Avalonia 跨平台框架。";
    }

    private static string RuntimeInfo =>
        $"{System.Runtime.InteropServices.RuntimeInformation.OSDescription.Trim()} " +
        $"{System.Runtime.InteropServices.RuntimeInformation.OSArchitecture}";

    partial void OnPanelChanged(int value)
    {
        if (value == 9 && Javas.Count == 0) _ = DetectJava();
        if (value == 4) _ = RefreshAboutAsync();
    }

    /// <summary>选择游戏目录（系统文件夹选择框）。</summary>
    [RelayCommand]
    private async Task BrowseGameDirectory()
    {
        try
        {
            var dir = await _storage.SelectFolder("选择游戏目录");
            if (!string.IsNullOrWhiteSpace(dir)) Settings.GameDirectory = dir;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Setup] 选择目录失败：{ex.Message}");
        }
    }

    /// <summary>探测本机 Java（pclcli java --json）。</summary>
    [RelayCommand]
    private async Task DetectJava()
    {
        JavaStatus = "正在探测…";
        try
        {
            var list = await _backend.DetectJavaAsync();
            Javas.Clear();
            foreach (var j in list)
            {
                Javas.Add(new JavaEntry
                {
                    Name = j.Display,
                    Home = string.IsNullOrEmpty(j.Home) ? j.Path : j.Home,
                    Executable = j.Path
                });
            }

            JavaStatus = list.Count > 0 ? $"检测到 {list.Count} 个 Java" : "未检测到 Java";
            _log.Info($"Java 探测完成：{list.Count} 个");
            SyncSelectedJava();
        }
        catch (Exception ex)
        {
            JavaStatus = ""; _notify.Error($"Java 探测失败：{ex.Message}");
            _log.Error($"Java 探测失败：{ex.Message}");
        }
    }

    /// <summary>把列表里的选中项对齐到设置里保存的 java 路径。</summary>
    private void SyncSelectedJava()
    {
        var path = Settings.JavaPath;
        _suppressJavaWriteBack = true;
        try
        {
            SelectedJava = string.IsNullOrWhiteSpace(path)
                ? null
                : Javas.FirstOrDefault(j => string.Equals(j.Executable, path, StringComparison.Ordinal));
        }
        finally
        {
            _suppressJavaWriteBack = false;
        }
    }

    partial void OnSelectedJavaChanged(JavaEntry? value)
    {
        if (_suppressJavaWriteBack) return;
        // 列表里点选即写回设置（null 表示改回自动选择）
        var path = value?.Executable ?? "";
        if (path == Settings.JavaPath) return;
        Settings.JavaPath = path;
        _log.Info(path.Length == 0 ? "Java 改为自动选择" : $"Java 指定为 {path}");
    }

    /// <summary>改回自动选择 Java。</summary>
    [RelayCommand]
    private void UseAutoJava()
    {
        Settings.JavaPath = string.Empty;
        SelectedJava = null;
    }

    /// <summary>打开日志文件（系统默认程序）。</summary>
    [RelayCommand]
    private void OpenLogFile()
    {
        try
        {
            if (!File.Exists(LogService.LogFile))
            {
                _log.Info("日志文件尚未生成");
                return;
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = LogService.LogFile,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            _log.Error($"打开日志文件失败：{ex.Message}");
        }
    }

    /// <summary>清空面板里的日志行（磁盘上的历史保留）。</summary>
    [RelayCommand]
    private void ClearLog() => _log.Clear();

    /// <summary>页面被换掉时解绑会话订阅与设置变更订阅，避免旧实例持续收到通知；同时关闭 Messenger 接收。</summary>
    public override void Dispose()
    {
        _session.Changed -= OnSessionChanged;
        Settings.PropertyChanged -= _onSettingsChanged;
        _downloads.Changed -= OnDownloadsChanged;
        _taowa.Changed -= OnTaowaChanged;
        _msLogin.StateChanged -= OnMsLoginStateChanged;
        IsActive = false;
    }

    /// <summary>把当前日志复制到剪贴板，方便贴到反馈里。</summary>
    [RelayCommand]
    private async Task CopyLog()
    {
        var text = string.Join(Environment.NewLine,
            _log.Lines.Select(l => $"[{l.Time}] {l.Level} {l.Text}"));
        if (text.Length == 0) text = "(暂无日志)";

        var window = (Avalonia.Application.Current?.ApplicationLifetime
            as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        var clipboard = window?.Clipboard;
        if (clipboard is not null) await clipboard.SetTextAsync(text);
    }
}
