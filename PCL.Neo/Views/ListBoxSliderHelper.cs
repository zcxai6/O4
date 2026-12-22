using System;
using System.Linq;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace PCL.Neo.Views;

/// <summary>
/// 给 ListBox 挂一个共享滑动蓝条：选中项变化时，蓝条用带过渡的 TranslateTransform.Y
/// 平滑滑到选中项的实际位置。项高固定与否都精确（直接读 ListBoxItem 布局位置），
/// 解决"每项各自 IsVisible 蓝条切换时闪现"的问题。
/// </summary>
public sealed class ListBoxSliderHelper
{
    private readonly ListBox _list;
    private readonly Border _bar;
    private readonly double _barHeight;
    private readonly TranslateTransform _transform;

    public ListBoxSliderHelper(ListBox list, Border bar, double barHeight = 24)
    {
        _list = list;
        _bar = bar;
        _barHeight = barHeight;

        // 持久 transform + Y 过渡：改变 Y 时蓝条平滑滑动，而不是瞬移
        _transform = new TranslateTransform(0, 0);
        _transform.Transitions = new Transitions
        {
            new DoubleTransition
            {
                Property = TranslateTransform.YProperty,
                Duration = TimeSpan.FromMilliseconds(180)
            }
        };
        _bar.RenderTransform = _transform;
        _bar.IsVisible = false;

        _list.SelectionChanged += OnSelectionChanged;
        _list.LayoutUpdated += OnLayoutUpdated;
        _list.Loaded += (_, _) => Update();
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e) => Update();

    private void OnLayoutUpdated(object? sender, EventArgs e) => Update();

    private void Update()
    {
        var item = _list.SelectedItem;
        if (item is null)
        {
            _bar.IsVisible = false;
            return;
        }

        var container = _list.GetVisualDescendants().OfType<ListBoxItem>()
            .FirstOrDefault(x => ReferenceEquals(x.DataContext, item));
        if (container is null || !container.IsMeasureValid) return;

        var point = container.TranslatePoint(new Point(0, 0), _list);
        if (point is null) return;

        var y = point.Value.Y + (container.Bounds.Height - _barHeight) / 2;
        Dispatcher.UIThread.Post(() =>
        {
            _bar.IsVisible = true;
            _transform.Y = y;
        }, DispatcherPriority.Render);
    }
}
