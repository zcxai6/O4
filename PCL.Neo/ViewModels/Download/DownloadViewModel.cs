using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using PCL.Neo.Services;

namespace PCL.Neo.ViewModels.Download;

/// <summary>左侧下载分类条目（对应 PCL 的 MyListItem）。</summary>
public sealed partial class DownloadCategory : ObservableObject
{
    public int Id { get; init; }

    public string Title { get; init; } = "";

    public Geometry Icon { get; init; } = PclIcons.Cube;

    /// <summary>分组标题（“社区资源”“安装”），不可点击。</summary>
    public bool IsHeader { get; init; }

    [ObservableProperty]
    private bool _isSelected;

    public bool Interactive => !IsHeader;
}

[MainViewModel(typeof(DownloadSubViewModel))]
public partial class DownloadViewModel : ViewModelBase
{
    private readonly DownloadSession _session;

    public ObservableCollection<DownloadCategory> Items { get; } =
    [
        new() { Id = 1, Title = "Minecraft", Icon = PclIcons.Cube, IsSelected = true },

        new() { Id = 0, Title = "社区资源", IsHeader = true },
        new() { Id = 2, Title = "模组", Icon = PclIcons.Puzzle },
        new() { Id = 3, Title = "整合包", Icon = PclIcons.Package },
        new() { Id = 4, Title = "数据包", Icon = PclIcons.FileArchive },
        new() { Id = 5, Title = "资源包", Icon = PclIcons.Layers },
        new() { Id = 6, Title = "光影", Icon = PclIcons.Sparkles },
        new() { Id = 7, Title = "世界", Icon = PclIcons.Globe },
        new() { Id = 8, Title = "收藏", Icon = PclIcons.Heart },

        new() { Id = 0, Title = "本地管理", IsHeader = true },
        new() { Id = 20, Title = "本地 Mod", Icon = PclIcons.Puzzle },
        new() { Id = 18, Title = "版本管理", Icon = PclIcons.Folder },
        new() { Id = 19, Title = "下载管理", Icon = PclIcons.Download }
    ];

    public DownloadViewModel(DownloadSession session)
    {
        _session = session;
        _session.Category = 1;
    }

    /// <summary>
    /// 共享蓝条的 Y 位置（相对 Panel 顶）。StackPanel 上边距 12，分组标题高 30、
    /// 可点项高 36，蓝条高 24 且垂直居中，所以偏移 = 12 + 累加高度 + 6。
    /// XAML 里对 TranslateTransform.Y 加过渡，切换时蓝条平滑滑下来而非闪现。
    /// </summary>
    public double IndicatorY
    {
        get
        {
            const double top = 12;
            double y = top;
            foreach (var item in Items)
            {
                if (item.IsSelected) return y + 6;
                y += item.IsHeader ? 30 : 36;
            }
            return top + 6;
        }
    }

    /// <summary>点击分类：切换选中态并通知右侧面板。</summary>
    public void Select(DownloadCategory category)
    {
        if (!category.Interactive) return;

        foreach (var i in Items) i.IsSelected = false;
        category.IsSelected = true;
        _session.Category = category.Id;
        OnPropertyChanged(nameof(IndicatorY));
    }
}
