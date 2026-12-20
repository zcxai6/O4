using System;
using System.Linq;
using System.Numerics;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;
using Avalonia.VisualTree;
using PCL.Neo.Animations.Easings;

namespace PCL.Neo.Services;

/// <summary>
/// 页面切换的「果冻」交错入场动画：新页面里的顶层卡片依次从下方弹入，
/// Scale + Offset + Opacity 三条曲线一起走 BackEaseOut，带轻微过冲回弹。
/// 对齐用户给的 Swift 版观感——是一个一个元素弹，不是整块淡入。
///
/// 用 Composition API（渲染线程动画），不占 UI 线程；动画开关关闭时不播放。
/// </summary>
public static class JellyEntrance
{
    // 时长/交错对齐 PCL-CE 的量级（AnimationService 的短促动画、按钮类 90~300ms）：
    // 交错 40ms、单体 360ms；过冲强度用 Weak（PCL-CE 的 BackEaseWithPowerOut 默认 Middle，
    // 这里收敛一档避免过弹，配合 FluentEaseOut 的页面淡入更连贯）。
    private const int StaggerMs = 40;
    private const int DurationMs = 360;

    /// <summary>
    /// 对 host 当前呈现页面的顶层子元素做交错弹入。
    /// allowOffset=false 时只播 Opacity（用于右栏：左栏宽度过渡期间右栏宽度在变，
    /// 叠 Offset 动画会偶发出现「整页左移被遮挡」的观感）。
    /// </summary>
    public static void Play(TransitioningContentControl host, bool allowOffset = true)
    {
        // ContentControl.Presenter 是模板里的主 presenter，它的 Child 即当前 Content
        // 经 DataTemplate 生成的 View。不要用 GetVisualDescendants().OfType<ContentPresenter>()
        // ——控件内部有大量子 presenter（21+ 个），最后一个根本不是页面根。
        var view = host.Presenter?.Child as Control;
        if (view is null) return;

        // UserControl 的视觉树：UserControl -> (Border/ContentPresenter) -> 根 Panel/Grid。
        // 往下钻到第一个 Panel/Grid 作为内容根；它的直接子元素就是「一个一个」的卡片/按钮。
        Control root = view;
        for (var depth = 0; depth < 4; depth++)
        {
            var child = root.GetVisualChildren().OfType<Control>().FirstOrDefault();
            if (child is null) break;
            root = child;
            if (root is Panel) break; // Panel 含 Grid/DockPanel/StackPanel/Canvas 等布局根
        }

        var cards = root.GetVisualChildren().OfType<Control>().ToList();
        // 过滤掉撑满的纯背景容器，只对有实际尺寸的元素弹入
        if (cards.Count == 0) cards.Add(root);
        if (cards.Count > 8) cards = cards.Take(8).ToList(); // 别弹太多，果冻感会变杂乱

        for (var i = 0; i < cards.Count; i++) Animate(cards[i], i, allowOffset);
    }

    private static void Animate(Control card, int index, bool allowOffset)
    {
        var visual = ElementComposition.GetElementVisual(card);
        if (visual is null) return;

        var compositor = visual.Compositor;
        var easing = new MyBackEaseOut(EasePower.Weak);
        var delay = TimeSpan.FromMilliseconds(index * StaggerMs);

        var opacity = compositor.CreateScalarKeyFrameAnimation();
        opacity.Duration = TimeSpan.FromMilliseconds(DurationMs);
        opacity.DelayTime = delay;
        opacity.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        opacity.InsertKeyFrame(0f, 0f, easing);
        opacity.InsertKeyFrame(1f, 1f, easing);
        opacity.Target = "Opacity";

        var offset = compositor.CreateVector3KeyFrameAnimation();
        offset.Duration = TimeSpan.FromMilliseconds(DurationMs);
        offset.DelayTime = delay;
        offset.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        offset.InsertKeyFrame(0f, new Vector3(0f, 10f, 0f), easing);
        offset.InsertKeyFrame(1f, new Vector3(0f, 0f, 0f), easing);
        offset.Target = "Offset";

        // 2026-12-14 二次修正：去掉 Scale 动画。以卡片中心为锚的 0.92→1 缩放即便终值正确，
        // 在动画中间态也会让卡片内容（尤其左对齐的 TextBlock）视觉上左右漂移，
        // 用户看到「下载页整体向左偏」。改为只做垂直位移 + 透明度交错弹入，
        // 由 MyBackEaseOut 的过冲提供 Q 弹手感，绝不会产生水平位移。
        // CenterPoint 复位，避免缩放锚点残留影响其它变换。
        visual.CenterPoint = Vector3.Zero;

        var group = compositor.CreateAnimationGroup();
        group.Add(opacity);
        if (allowOffset) group.Add(offset);
        visual.StartAnimationGroup(group);
    }
}
