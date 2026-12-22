using System.Collections.ObjectModel;
using PCL.Neo.Services;
using PCL.Neo.ViewModels;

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

    public ObservableCollection<SideNavItem> Items { get; } =
    [
        new() { Id = int.MinValue, Title = "游戏", IsHeader = true },
        new() { Id = 0, Title = "启动选项", Icon = PclIcons.Rocket, IsSelected = true },
        new() { Id = 21, Title = "账号", Icon = PclIcons.Bubbles },
        new() { Id = 9, Title = "Java 与内存", Icon = PclIcons.Coffee },

        new() { Id = int.MinValue, Title = "启动器", IsHeader = true },
        new() { Id = 1, Title = "界面", Icon = PclIcons.Palette },
        new() { Id = 11, Title = "语言", Icon = PclIcons.Globe },
        new() { Id = 12, Title = "后台设置", Icon = PclIcons.Gear },
        new() { Id = 13, Title = "下载设置", Icon = PclIcons.Download },
        new() { Id = 22, Title = "扩展功能", Icon = PclIcons.Cube },

        new() { Id = int.MinValue, Title = "关于", IsHeader = true },
        new() { Id = 4, Title = "关于与鸣谢", Icon = PclIcons.Info },
        new() { Id = 14, Title = "开源协议", Icon = PclIcons.FileText },
        new() { Id = 8, Title = "检查更新", Icon = PclIcons.Refresh },
        new() { Id = 6, Title = "反馈", Icon = PclIcons.MessageCircle },
        new() { Id = 5, Title = "运行日志", Icon = PclIcons.Scroll }
    ];

    public SetupViewModel(SetupSession session)
    {
        _session = session;
        _session.Category = 0;
    }

    /// <summary>共享滑动蓝条的 Y 位置。</summary>
    public double IndicatorY => NavIndicatorHelper.Compute(Items, x => x.IsHeader, x => x.IsSelected);

    /// <summary>点击分类：切换选中态并通知右侧面板。</summary>
    public void Select(SideNavItem item)
    {
        if (!item.Interactive) return;

        foreach (var i in Items) i.IsSelected = false;
        item.IsSelected = true;
        _session.Category = item.Id;
        OnPropertyChanged(nameof(IndicatorY));
    }
}
