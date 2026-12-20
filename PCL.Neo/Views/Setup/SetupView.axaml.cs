using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using PCL.Neo.ViewModels;
using PCL.Neo.ViewModels.Setup;

namespace PCL.Neo.Views.Setup;

public partial class SetupView : UserControl
{
    public SetupView()
    {
        InitializeComponent();
    }

    private void OnItemTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: SideNavItem item } && DataContext is SetupViewModel vm)
        {
            vm.Select(item);
        }
    }
}
