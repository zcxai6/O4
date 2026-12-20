using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCL.Neo.Controls;
using PCL.Neo.Services;

namespace PCL.Neo.ViewModels.Online;

/// <summary>联机页右侧内容：只保留陶瓦联机，技术词收进「高级」折叠区。</summary>
[SubViewModel(typeof(OnlineViewModel))]
public partial class OnlineSubViewModel : ViewModelBase
{
    private readonly LauncherSettings _settings;
    private readonly TaowaService _taowa;

    [ObservableProperty] private TaowaState _taowaState = TaowaState.NotConfigured;
    [ObservableProperty] private string _taowaRoomCode = "";
    [ObservableProperty] private string _taowaVirtualIp = "";
    [ObservableProperty] private string _taowaStatus = "";
    [ObservableProperty] private string _taowaJoinCode = "";
    [ObservableProperty] private bool _taowaIsConnected;
    [ObservableProperty] private bool _taowaIsNotConfigured = true;
    [ObservableProperty] private bool _taowaIsPaused;

    public string PauseButtonText => TaowaIsPaused ? "继续" : "暂停";

    /// <summary>核心缺失或连接失败时不留空白页，显示原版的挖矿占位动画。</summary>
    public bool ShowIncompleteAnimation => TaowaIsNotConfigured || TaowaState == TaowaState.Error;

    public MyLoading.LoadingState IncompleteState => TaowaIsNotConfigured
        ? MyLoading.LoadingState.Loading
        : MyLoading.LoadingState.Error;

    public string IncompleteText => TaowaIsNotConfigured
        ? "联机还未完成"
        : "联机没能连上，点「创建房间」再试一次";

    public string ConnectionText => TaowaIsPaused
        ? "已暂停 · 点「继续」恢复"
        : TaowaIsConnected ? "已连接 · 朋友可以直接进你的世界" : "未连接";

    /// <summary>陶瓦内核（EasyTier）官方下载页。</summary>
    public const string CoreDownloadUrl = "https://github.com/EasyTier/EasyTier/releases";

    [ObservableProperty] private string _coreHint = "";

    /// <summary>打开内核下载页，并说明下载后放哪。</summary>
    [RelayCommand]
    private void DownloadCore()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(CoreDownloadUrl)
            {
                UseShellExecute = true
            });
            CoreHint = "已打开发布页。下载对应平台的 easytier-core 后，放到应用包 Contents/Resources/taowa/taowa（或 PATH 里），重启启动器即可。";
        }
        catch (Exception ex)
        {
            CoreHint = "";
            UserNotice.Error($"打开下载页失败：{ex.Message}");
        }
    }

    partial void OnTaowaStateChanged(TaowaState value)
    {
        TaowaIsConnected = value == TaowaState.Connected;
        TaowaIsNotConfigured = value == TaowaState.NotConfigured;
        TaowaIsPaused = value == TaowaState.Paused;
        OnPropertyChanged(nameof(ConnectionText));
        OnPropertyChanged(nameof(PauseButtonText));
        OnPropertyChanged(nameof(ShowIncompleteAnimation));
        OnPropertyChanged(nameof(IncompleteState));
        OnPropertyChanged(nameof(IncompleteText));
        OnPropertyChanged(nameof(ShowRoomControls));
        CreateRoomCommand.NotifyCanExecuteChanged();
        JoinRoomCommand.NotifyCanExecuteChanged();
        PauseResumeCommand.NotifyCanExecuteChanged();
        CloseRoomCommand.NotifyCanExecuteChanged();
    }

    public OnlineSubViewModel(LauncherSettings settings, TaowaService taowa)
    {
        _settings = settings;
        _taowa = taowa;
        _taowa.Changed += OnTaowaChanged;
        SyncTaowa();
        IsActive = true;
    }

    private void SyncTaowa()
    {
        TaowaState = _taowa.State;
        TaowaRoomCode = _taowa.RoomCode;
        TaowaVirtualIp = _taowa.VirtualIp;
        TaowaStatus = _taowa.StatusText;
    }

    private void OnTaowaChanged() => Avalonia.Threading.Dispatcher.UIThread.Post(SyncTaowa);

    /// <summary>已在房间里（含暂停）时不允许再建 / 再入，否则会先杀掉正在运行的联机核心。</summary>
    private bool CanOperateRoom() => !TaowaIsConnected && !TaowaIsPaused;

    public bool ShowRoomControls => TaowaIsConnected || TaowaIsPaused;

    [RelayCommand(CanExecute = nameof(CanOperateRoom))]
    private void CreateRoom() => _taowa.CreateRoom();

    [RelayCommand(CanExecute = nameof(CanOperateRoom))]
    private void JoinRoom() => _taowa.JoinRoom(TaowaJoinCode);

    [RelayCommand(CanExecute = nameof(ShowRoomControls))]
    private void PauseResume()
    {
        if (TaowaIsPaused) _taowa.Resume();
        else _taowa.Pause();
    }

    [RelayCommand(CanExecute = nameof(ShowRoomControls))]
    private void CloseRoom() => _taowa.CloseRoom();

    public override void Dispose()
    {
        _taowa.Changed -= OnTaowaChanged;
        // 开启「后台保活」时，离开联机页不杀核心进程；显式关闭房间或退出启动器才停。
        if (!_settings.TaowaKeepAlive) _taowa.Leave();
        IsActive = false;
    }
}
