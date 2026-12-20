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

    public event Action? StateChanged;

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
            var sub = _accounts.StartMicrosoftDeviceCodeFlowAsync().Subscribe(
                state => HandleState(state, logger),
                ex =>
                {
                    IsLogging = false;
                    StatusText = "登录失败：" + ex.Message;
                    logger?.Invoke($"微软登录失败：{ex.Message}");
                    Raise();
                },
                () =>
                {
                    if (IsLogging)
                    {
                        IsLogging = false;
                        StatusText = "登录流程已结束";
                        Raise();
                    }
                });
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

    private void Raise() => StateChanged?.Invoke();

    public void Dispose()
    {
        _subscription?.Dispose();
        _subscription = null;
    }
}
