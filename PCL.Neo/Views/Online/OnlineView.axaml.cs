using Avalonia.Controls;
using Avalonia.Input;
using PCL.Neo.ViewModels.Online;

namespace PCL.Neo.Views.Online;

public partial class OnlineView : UserControl
{
    public OnlineView()
    {
        InitializeComponent();
    }

    private void OnItemTapped(object? sender, TappedEventArgs e)
    {
        if (sender is not Border { DataContext: OnlineCategory category }) return;
        if (DataContext is OnlineViewModel vm) vm.Select(category);
    }
}
