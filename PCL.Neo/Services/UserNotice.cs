using System.Threading.Tasks;
using CommunityToolkit.Mvvm.DependencyInjection;

namespace PCL.Neo.Services;

/// <summary>
/// 面向用户的信息呈现总入口（PCL 风格）。
///
/// 短提示 / 操作结果 / 错误一律走左下角横幅通知（蓝=信息、绿=成功、黄=提醒、红=失败），
/// 需要用户做决定或阅读长内容时走模态弹窗。状态卡片和进度文字只承载「进行中」的进度，
/// 不再拿它们当错误输出的地方。
///
/// 服务未挂载时静默降级（横幅会排队到窗口 Loaded 后补显示），不抛异常、不打断业务流程。
/// </summary>
public static class UserNotice
{
    private static NotifyService? Notify => Ioc.Default.GetService<NotifyService>();
    private static O4DialogService? Dialogs => Ioc.Default.GetService<O4DialogService>();

    public static void Info(string text) => Notify?.Info(text);
    public static void Success(string text) => Notify?.Success(text);
    public static void Warn(string text) => Notify?.Warning(text);
    public static void Error(string text) => Notify?.Error(text);

    /// <summary>需要用户决策的提示，返回按下的按钮文字（关闭时为空串）。带 key 的弹窗可被流程结束时自动收起。</summary>
    public static Task<string> AskAsync(string title, string text, string[] buttons, bool warn = false, string key = "") =>
        Dialogs?.ShowAsync(new DialogRequest(title, text, buttons, warn, key)) ?? Task.FromResult("");

    /// <summary>流程结束时收起对应的弹窗，不误关其他弹窗。</summary>
    public static void Close(string key) => Dialogs?.CloseByKey(key);

    /// <summary>只读确认框。</summary>
    public static Task<string> AlertAsync(string title, string text, bool warn = false) =>
        AskAsync(title, text, ["知道了"], warn);
}
