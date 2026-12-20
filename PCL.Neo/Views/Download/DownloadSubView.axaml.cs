using System.Linq;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PCL.Neo.ViewModels.Download;

namespace PCL.Neo.Views.Download;

public partial class DownloadSubView : UserControl
{
    private bool _autoLoadAttached;

    public DownloadSubView()
    {
        InitializeComponent();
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
