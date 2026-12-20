using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using PCL.Neo.ViewModels;
using PCL.Neo.ViewModels.Other;

namespace PCL.Neo.Views.Other;

public partial class OtherView : UserControl
{
    public OtherView()
    {
        InitializeComponent();
    }

    private void OnItemTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: SideNavItem item } && DataContext is OtherViewModel vm)
        {
            vm.Select(item);
        }
    }
}
