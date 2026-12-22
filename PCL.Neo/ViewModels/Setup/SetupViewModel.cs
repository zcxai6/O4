using System.Collections.ObjectModel;
using PCL.Neo.Services;

namespace PCL.Neo.ViewModels.Setup;

/// <summary>
/// 设置页左侧导航（按 PCL 的 PageSetupLeft.xaml 分组：游戏 / 启动器 / 关于）。
/// 注：联机入口统一走底部主导航的「联机」，版本管理统一走下载页的「版本管理」，
/// 这里不再重复放置「游戏联机」「游戏管理」。
/// </summary>
[MainViewModel(typeof(SetupSubViewModel))]
public partial class SetupViewModel : ViewModelBase
{
    private readonly SetupSession _session;

    /// <summary>便携版只保留启动必需的设置：启动选项 / 账号 / Java 与内存。</summary>
    public ObservableCollection<SideNavItem> Items { get; } =
    [
        new() { Id = 0, Title = "启动选项", Icon = PclIcons.Rocket, IsSelected = true },
        new() { Id = 21, Title = "账号", Icon = PclIcons.Bubbles },
        new() { Id = 9, Title = "Java 与内存", Icon = PclIcons.Coffee },
        new() { Id = 23, Title = "获取完整版", Icon = PclIcons.Download }
    ];

    public SetupViewModel(SetupSession session)
    {
        _session = session;
        _session.Category = 0;
    }

    /// <summary>点击分类：切换选中态并通知右侧面板。</summary>
    public void Select(SideNavItem item)
    {
        if (!item.Interactive) return;

        foreach (var i in Items) i.IsSelected = false;
        item.IsSelected = true;
        _session.Category = item.Id;
    }
}
