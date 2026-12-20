using System;
using System.Reactive.Disposables;
using PCL.Neo.Core.Service.Accounts;
using PCL.Neo.Core.Service.Accounts.MicrosoftAuth;

namespace PCL.Neo.Services;

/// <summary>
/// 微软账号设备码登录的 UI 状态封装。移植 PCL-CE 的 PageLoginMsViewModel 流程到 O4：
/// O4 的 IAccountService 已提供完整设备码流程（IObservable&lt;DeviceFlowState&gt;），
/// 这里只负责把状态流翻译成可绑定的属性，并在成功时保存账号。
/// </summary>
public sealed class MicrosoftLoginService : IDisposable
{
    private readonly IAccountService _accounts;
    private CompositeDisposable? _subscription;

    public MicrosoftLoginService(IAccountService accounts)
    {
        _accounts = accounts;
    }

    public bool IsLogging { get; private set; }
    public string UserCode { get; private set; } = "";
    public string VerificationUri { get; private set; } = "";
    public string StatusText { get; private set; } = "尚未登录";
    public bool LoginSucceeded { get; private set; }
    public string? CurrentAccountName { get; private set; }

    /// <summary>是否有需要展示的状态（含失败原因），用于让「登录状态」卡片在失败后依然可见。</summary>
    public bool HasStatus => StatusText != "尚未登录";

    public event Action? StateChanged;

    private static void OnUi(Action action)
    {
        var d = Avalonia.Threading.Dispatcher.UIThread;
        if (d.CheckAccess()) action();
        else d.Post(action);
    }

    /// <summary>读取当前选中的账号名（用于显示）。</summary>
    public async System.Threading.Tasks.Task RefreshCurrentAccountAsync()
    {
        try
        {
            var acc = await _accounts.GetSelectedAccountAsync();
            CurrentAccountName = acc?.GetDisplayName();
            Raise();
        }
        catch
        {
            // 账号读取失败不该影响设置页
        }
    }

    /// <summary>开始设备码登录（幂等：登录中重复调用无效）。</summary>
    public void StartLogin(Action<string>? log = null)
    {
        if (IsLogging) return;
        var logger = log;
        IsLogging = true;
        LoginSucceeded = false;
        UserCode = "";
        VerificationUri = "";
        StatusText = "正在请求设备码…";
        Raise();

        _subscription?.Dispose();
        _subscription = new CompositeDisposable();
        try
        {
            // 设备码流用 Observable.Create + ConfigureAwait(false)，回调在线程池线程。
            // 所有状态更新必须切回 UI 线程，否则 Avalonia 绑定不刷新甚至跨线程异常，
            // 用户看到的就是「点了微软登录没反应」。
            var sub = _accounts.StartMicrosoftDeviceCodeFlowAsync().Subscribe(
                state => OnUi(() => HandleState(state, logger)),
                ex => OnUi(() =>
                {
                    IsLogging = false;
                    StatusText = "登录失败：" + ex.Message;
                    logger?.Invoke($"微软登录失败：{ex.Message}");
                    CommunityToolkit.Mvvm.DependencyInjection.Ioc.Default.GetService<NotifyService>()
                        ?.Error("微软登录失败：" + ex.Message);
                    Raise();
                }),
                () => OnUi(() =>
                {
                    if (IsLogging)
                    {
                        IsLogging = false;
                        StatusText = "登录流程已结束";
                        Raise();
                    }
                }));
            _subscription.Add(sub);
        }
        catch (Exception ex)
        {
            IsLogging = false;
            StatusText = "登录启动失败：" + ex.Message;
            logger?.Invoke($"微软登录启动失败：{ex.Message}");
            Raise();
        }
    }

    private async void HandleState(DeviceFlowState state, Action<string>? log)
    {
        try
        {
            switch (state)
            {
            case DeviceFlowAwaitUser awaitUser:
                UserCode = awaitUser.UserCode;
                VerificationUri = awaitUser.VerificationUri;
                StatusText = "请在浏览器打开验证网址，输入设备码完成登录";
                break;
            case DeviceFlowPolling:
                StatusText = "已收到设备码，正在等待你在浏览器确认…";
                break;
            case DeviceFlowGetAccountInfo:
                StatusText = "正在获取账号信息…";
                break;
            case DeviceFlowSucceeded succeeded:
                IsLogging = false;
                LoginSucceeded = true;
                try
                {
                    await _accounts.SaveAccountAsync(succeeded.Account);
                    await _accounts.SetSelectedAccountAsync(succeeded.Account.Uuid);
                    CurrentAccountName = succeeded.Account.GetDisplayName();
                    StatusText = $"登录成功：{CurrentAccountName}";
                    log?.Invoke($"微软账号登录成功：{CurrentAccountName}");
                    CommunityToolkit.Mvvm.DependencyInjection.Ioc.Default.GetService<NotifyService>()
                        ?.Success($"已登录微软账号：{CurrentAccountName}");
                }
                catch (Exception ex)
                {
                    StatusText = "账号已验证，但保存失败：" + ex.Message;
                    log?.Invoke($"微软账号保存失败：{ex.Message}");
                }
                break;
            case DeviceFlowDeclined:
                IsLogging = false;
                StatusText = "你拒绝了授权，登录已取消";
                break;
            case DeviceFlowExpired:
                IsLogging = false;
                StatusText = "设备码已过期，请重新登录";
                break;
            case DeviceFlowInternetError:
                IsLogging = false;
                StatusText = "网络连接失败，请检查网络后重试";
                break;
            case DeviceFlowJsonError:
                IsLogging = false;
                StatusText = "服务器返回异常，请稍后重试";
                break;
            default:
                StatusText = "登录状态：" + state.GetType().Name;
                break;
            }
            Raise();
        }
        catch (Exception ex)
        {
            // async void 里的异常不能漏出去，否则会直接带走进程
            IsLogging = false;
            StatusText = "登录过程出错：" + ex.Message;
            log?.Invoke($"微软登录状态处理失败：{ex.Message}");
            Raise();
        }
    }

    private void Raise() => StateChanged?.Invoke();

    public void Dispose()
    {
        _subscription?.Dispose();
        _subscription = null;
    }
}
