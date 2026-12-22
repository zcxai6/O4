using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using PCL.Neo.Views;

namespace PCL.Neo.Views.Home;

public partial class HomeView : UserControl
{
    public HomeView()
    {
        InitializeComponent();
        _ = new ListBoxSliderHelper(InstanceListBox, InstanceSlider);
    }
}

