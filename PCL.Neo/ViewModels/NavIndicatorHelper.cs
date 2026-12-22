using System.Collections.Generic;

namespace PCL.Neo.ViewModels;

/// <summary>
/// 侧栏共享滑动蓝条的位置计算。所有左导航（下载/设置/其他）页面结构一致：
/// 分组标题高 30、可点项高 36、列表顶部留白 12、蓝条高 24 垂直居中 (+6)。
/// VM 暴露 IndicatorY，XAML 对 TranslateTransform.Y 加过渡，切换时蓝条平滑滑下。
/// </summary>
public static class NavIndicatorHelper
{
    public const double HeaderHeight = 30;
    public const double ItemHeight = 36;
    public const double TopMargin = 12;
    public const double BarOffset = 6;

    /// <summary>根据带 IsHeader/IsSelected 的条目集合算蓝条 Y。</summary>
    public static double Compute<T>(IEnumerable<T> items, System.Func<T, bool> isHeader,
        System.Func<T, bool> isSelected)
    {
        var y = TopMargin;
        foreach (var item in items)
        {
            if (isSelected(item)) return y + BarOffset;
            y += isHeader(item) ? HeaderHeight : ItemHeight;
        }
        return y - ItemHeight + BarOffset;
    }
}
