using System;
using System.Globalization;
using Avalonia.Data.Converters;

namespace PCL.Neo.Converters;

/// <summary>
/// bool → Opacity（true=1 / false=0）。
/// 设置页各分类面板用它替代 IsVisible：IsVisible=false 会把元素移出布局，
/// Panel 高度随分类内容瞬间跳变，视觉上像「输入框切换时从小拉大」。
/// 改成 Opacity 后元素仍占位、高度恒定，切换只剩交叉淡入；
/// 配套把 IsHitTestVisible 也绑到同一个 bool，隐藏分类不拦截点击。
/// </summary>
public sealed class BoolToOpacityConverter : IValueConverter
{
    public static readonly BoolToOpacityConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is bool b && b ? 1d : 0d;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is double d && d > 0.5d;
}
