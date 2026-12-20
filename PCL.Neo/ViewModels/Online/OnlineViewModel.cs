using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using PCL.Neo.Services;

namespace PCL.Neo.ViewModels.Online;

/// <summary>联机左侧导航条目（第 7 项改造后只剩一项）。</summary>
public sealed partial class OnlineCategory : ObservableObject
{
    public string Title { get; init; } = "";
    public Geometry Icon { get; init; } = PclIcons.Taowa;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>
/// 联机页主 ViewModel。原来 4 个 tab（局域网世界 / 服务器列表 / 直接连接 / 陶瓦联机）
/// 按用户要求全部删掉，只保留「陶瓦联机」，且默认选中。
/// 面板状态不再需要左右共享的 Session，故一并移除。
/// </summary>
[MainViewModel(typeof(OnlineSubViewModel))]
public partial class OnlineViewModel : ViewModelBase
{
    public ObservableCollection<OnlineCategory> Items { get; } =
    [
        new() { Title = "和朋友一起玩", Icon = PclIcons.Taowa, IsSelected = true }
    ];

    /// <summary>点击唯一的分类：只维护选中态，不再触发面板切换。</summary>
    public void Select(OnlineCategory category)
    {
        foreach (var i in Items) i.IsSelected = false;
        category.IsSelected = true;
    }
}
