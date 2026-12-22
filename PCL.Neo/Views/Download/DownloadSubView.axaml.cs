using System.Linq;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PCL.Neo.ViewModels.Download;
using PCL.Neo.Views;

namespace PCL.Neo.Views.Download;

public partial class DownloadSubView : UserControl
{
    private bool _autoLoadAttached;

    public DownloadSubView()
    {
        InitializeComponent();

        // 共享滑动蓝条：版本列表 / 模组资源列表 / 版本管理列表
        _ = new ListBoxSliderHelper(VersionListBox, VersionSlider);
        _ = new ListBoxSliderHelper(ResourcesListBox, ResourceSlider);
        _ = new ListBoxSliderHelper(InstalledListBox, InstalledSlider);

        Loaded += (_, _) => Dispatcher.UIThread.Post(AttachAutoLoad, DispatcherPriority.Loaded);
    }

    private void AttachAutoLoad()
    {
        if (_autoLoadAttached) return;
        var sv = ResourcesListBox.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
        if (sv is null) return;
        _autoLoadAttached = true;

        sv.ScrollChanged += (_, _) =>
        {
            if (sv.Extent.Height <= sv.Viewport.Height) return;
            if (sv.Offset.Y + sv.Viewport.Height < sv.Extent.Height - 60) return;
            if (DataContext is DownloadSubViewModel vm) vm.LoadMoreCommand.Execute(null);
        };
    }
}
