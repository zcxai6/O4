using Avalonia.Animation.Easings;
using System;

namespace PCL.Neo.Animations.Easings;

/// <summary>
/// 幂次缓出曲线，复刻 PCL-CE 的 FluentEaseOut（PCL.Core.UI.Animation.Easings.FluentEaseOut）。
/// PCL 的按钮/颜色/页面淡入类动画默认用这条曲线，比 BackEaseOut 更"顺"、不带过冲；
/// 果冻弹入仍用 MyBackEaseOut（与 PCL-CE 的 BackEaseWithPowerOut 公式一致）。
/// </summary>
public class FluentEaseOut : Easing
{
    private readonly double _power;

    public FluentEaseOut() : this(EasePower.Middle) { }

    public FluentEaseOut(EasePower power = EasePower.Middle)
    {
        _power = (double)power;
    }

    public override double Ease(double progress)
    {
        var t = Math.Clamp(progress, 0d, 1d);
        return 1d - Math.Pow(1d - t, _power);
    }
}
