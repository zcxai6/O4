using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using PCL.Neo.ViewModels.Download;

namespace PCL.Neo.Views.Download;

public partial class DownloadView : UserControl
{
    public DownloadView()
    {
        InitializeComponent();
    }

    private void OnItemTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: DownloadCategory category } &&
            DataContext is DownloadViewModel vm)
        {
            vm.Select(category);
        }
    }
}
