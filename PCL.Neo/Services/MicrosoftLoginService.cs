using System;
using System.Diagnostics;
using System.Reactive.Disposables;
using System.Threading.Tasks;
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
    private const string LoginDialogKey = "ms-login";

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
                    // 通知只给用户看短句，完整堆栈写日志（NRE 的根因必须留证据）
                    logger?.Invoke("微软登录失败完整堆栈：" + ex);
                    Fail($"微软登录失败：{ex.Message}", logger);
                }),
                () => OnUi(() =>
                {
                    if (IsLogging) Warn("登录流程已结束，可重新尝试");
                }));
            _subscription.Add(sub);
        }
        catch (Exception ex)
        {
            // 用户点名的那一条：不该显示成登录状态卡片里的「登录启动失败」，
            // 而是左下角红色通知「启动失败」。
            Fail($"启动失败：{ex.Message}", logger);
        }
    }

    /// <summary>设备码弹窗：PCL-CE 的 MyMsgLoginViewModel 做法，Core 不抢浏览器焦点。</summary>
    private async Task ShowDeviceCodeAsync(string code, string uri)
    {
        var choice = await UserNotice.AskAsync("微软账号登录",
            $"设备码：{code}\n\n在浏览器打开下面的网址、输入设备码完成验证，然后回到启动器等待：\n{uri}",
            ["打开验证网址", "复制设备码", "关闭"], key: LoginDialogKey);
        if (choice == "打开验证网址")
            OpenVerificationUri(uri);
        else if (choice == "复制设备码")
        {
            var copied = await FeedbackService.CopyToClipboardAsync(code);
            if (copied) UserNotice.Success("设备码已复制，去浏览器粘贴即可");
            else UserNotice.Warn("复制失败，请手动记下设备码");
        }
    }

    /// <summary>只有用户主动点开时才碰浏览器，且失败要给出红色通知而不是打断登录流。</summary>
    internal static void OpenVerificationUri(string uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            UserNotice.Error($"打开验证网址失败：{ex.Message}");
        }
    }

    /// <summary>失败统一出口：清掉登录中状态、状态卡片复位、红色通知 + 日志。</summary>
    private void Fail(string text, Action<string>? log = null)
    {
        IsLogging = false;
        LoginSucceeded = false;
        StatusText = "尚未登录";
        UserNotice.Close(LoginDialogKey);
        UserNotice.Error(text);
        log?.Invoke(text);
        Raise();
    }

    /// <summary>非致命终态（拒绝 / 过期 / 网络 / 服务器）：黄色通知，同样不占状态卡片。</summary>
    private void Warn(string text, Action<string>? log = null)
    {
        IsLogging = false;
        StatusText = "尚未登录";
        UserNotice.Close(LoginDialogKey);
        UserNotice.Warn(text);
        log?.Invoke(text);
        Raise();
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
                StatusText = "设备码已就绪，按弹窗提示完成验证";
                // PCL-CE 风格：弹窗里给设备码和网址，用户自己点开浏览器。
                // 不 await，轮询照常进行，弹窗等用户操作即可。
                _ = ShowDeviceCodeAsync(awaitUser.UserCode, awaitUser.VerificationUri);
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
                UserNotice.Close(LoginDialogKey); // 收起设备码弹窗，别让模态遮罩挡住成功提示
                try
                {
                    await _accounts.SaveAccountAsync(succeeded.Account);
                    await _accounts.SetSelectedAccountAsync(succeeded.Account.Uuid);
                    CurrentAccountName = succeeded.Account.GetDisplayName();
                    StatusText = $"登录成功：{CurrentAccountName}";
                    log?.Invoke($"微软账号登录成功：{CurrentAccountName}");
                    UserNotice.Success($"已登录微软账号：{CurrentAccountName}");
                }
                catch (Exception ex)
                {
                    Fail($"账号已验证，但保存失败：{ex.Message}", log);
                }
                break;
            case DeviceFlowDeclined:
                Warn("你拒绝了授权，登录已取消", log);
                break;
            case DeviceFlowExpired:
                Warn("设备码已过期，请重新登录", log);
                break;
            case DeviceFlowInternetError:
                Fail("网络连接失败，请检查网络后重试", log);
                break;
            case DeviceFlowJsonError:
                Fail("服务器返回异常，请稍后重试", log);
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
            Fail($"登录过程出错：{ex.Message}", log);
        }
    }

    private void Raise() => StateChanged?.Invoke();

    public void Dispose()
    {
        _subscription?.Dispose();
        _subscription = null;
    }
}
