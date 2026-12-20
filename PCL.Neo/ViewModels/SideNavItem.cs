using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using PCL.Neo.Services;

namespace PCL.Neo.ViewModels;

/// <summary>
/// 左侧导航条目（对应 PCL 的 MyListItem）：可点击项或分组标题。
/// </summary>
public sealed partial class SideNavItem : ObservableObject
{
    public int Id { get; init; }

    public string Title { get; init; } = "";

    public Geometry Icon { get; init; } = PclIcons.Cube;

    /// <summary>分组标题（「游戏」「启动器」…），不可点击。</summary>
    public bool IsHeader { get; init; }

    [ObservableProperty] private bool _isSelected;

    public bool Interactive => !IsHeader;
}
