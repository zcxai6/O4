using System;
using PCL.Neo.ViewModels;

namespace PCL.Neo.Services;

/// <summary>
/// 页面服务：集中页面元数据与导航相关的决策（左栏宽度、页面所属主 VM）。
/// 从 MainWindow / NavigationService 的散落判断里抽出来，改布局只需动这一处。
/// </summary>
public sealed class PageService
{
    /// <summary>首页左栏宽（容纳实例列表/启动按钮）。</summary>
    public const double HomeLeftWidth = 300;

    /// <summary>其它页面左栏宽（只放导航项）。</summary>
    public const double CompactLeftWidth = 180;

    /// <summary>按主 ViewModel 给出左栏宽度；未知页面用紧凑宽度。</summary>
    public static double LeftWidthFor(ViewModelBase? mainVm) =>
        mainVm is ViewModels.Home.HomeViewModel ? HomeLeftWidth : CompactLeftWidth;

    /// <summary>该主 VM 是否是首页（页面服务统一判定，别处不再写死类型名）。</summary>
    public static bool IsHome(ViewModelBase? mainVm) => mainVm is ViewModels.Home.HomeViewModel;
}
