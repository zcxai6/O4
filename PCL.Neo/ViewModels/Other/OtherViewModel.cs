using System.Collections.ObjectModel;
using PCL.Neo.Services;
using PCL.Neo.ViewModels;

namespace PCL.Neo.ViewModels.Other;

/// <summary>
/// 其他页左侧导航（对应 PCL 的 PageOtherLeft：帮助 / 社区 / 关于）。
/// </summary>
[MainViewModel(typeof(OtherSubViewModel))]
public partial class OtherViewModel : ViewModelBase
{
    private readonly OtherSession _session;

    public ObservableCollection<SideNavItem> Items { get; } =
    [
        new() { Id = int.MinValue, Title = "帮助", IsHeader = true },
        new() { Id = 1, Title = "帮助", Icon = PclIcons.HelpCircle, IsSelected = true },
        new() { Id = 2, Title = "常见问题", Icon = PclIcons.MessageCircle },

        new() { Id = int.MinValue, Title = "社区", IsHeader = true },
        new() { Id = 3, Title = "百宝箱", Icon = PclIcons.Gift },
        new() { Id = 4, Title = "反馈与投票", Icon = PclIcons.ThumbsUp },

        new() { Id = int.MinValue, Title = "关于", IsHeader = true },
        new() { Id = 5, Title = "关于与鸣谢", Icon = PclIcons.Info },
        new() { Id = 6, Title = "开源许可", Icon = PclIcons.FileText }
    ];

    public OtherViewModel(OtherSession session)
    {
        _session = session;
        _session.Category = 1;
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
