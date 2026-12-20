using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace PCL.Neo.ViewModels;

/// <summary>
/// 所有页面 ViewModel 的基类。实现 <see cref="IDisposable"/>：页面被换掉（导航离开）时，
/// <see cref="NavigationService"/> 会调用 <see cref="Dispose"/>，子类在此解绑会话/事件订阅，
/// 避免旧实例继续收到通知（详见 DownloadSubViewModel / SetupSubViewModel 的 override）。
/// </summary>
public class ViewModelBase : ObservableRecipient, IDisposable
{
    /// <summary>
    /// 页面被换掉时由 <see cref="NavigationService"/> 调用。默认无操作；
    /// 子类按需 override，解绑事件/会话订阅并释放资源。
    /// </summary>
    public virtual void Dispose()
    {
    }
}
