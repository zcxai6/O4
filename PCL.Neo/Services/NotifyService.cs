using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;

namespace PCL.Neo.Services;

/// <summary>提示类型，对齐 PCL-CE 的 HintKind。</summary>
public enum NotifyKind { Info, Success, Warning, Error }

/// <summary>
/// 左下角横幅通知。还原 PCL / PCL-CE 的「小横幅飘过去」：
/// 成功绿、错误红、警告黄、信息蓝，从左滑入 → 停留 → 淡出，多条排队不互相覆盖。
/// 视觉在 C# 里构建（与 PCL-CE 的 MyToast/MyHint 一致），避免 XAML 动画绑定踩坑。
/// </summary>
public sealed class NotifyService
{
    private Panel? _layer;
    private readonly Queue<(string Text, NotifyKind Kind)> _pending = new();
    private readonly List<Border> _active = [];

    private static readonly Color Green = Color.FromRgb(0x2E, 0xA0, 0x5B);
    private static readonly Color Red = Color.FromRgb(0xD6, 0x3B, 0x3B);
    private static readonly Color Yellow = Color.FromRgb(0xD9, 0x9A, 0x1F);
    private static readonly Color Blue = Color.FromRgb(0x13, 0x70, 0xF3);

    /// <summary>窗口就绪后由 MainWindow 调用，挂上呈现层并补显示排队的提示。</summary>
    public void Attach(Panel layer)
    {
        _layer = layer;
        while (_pending.Count > 0)
        {
            var (text, kind) = _pending.Dequeue();
            Present(text, kind);
        }
    }

    public void Success(string text) => Show(text, NotifyKind.Success);
    public void Error(string text) => Show(text, NotifyKind.Error);
    public void Warning(string text) => Show(text, NotifyKind.Warning);
    public void Info(string text) => Show(text, NotifyKind.Info);

    public void Show(string text, NotifyKind kind)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Show(text, kind));
            return;
        }
        if (_layer is null) { _pending.Enqueue((text, kind)); return; }
        Present(text, kind);
    }

    private void Present(string text, NotifyKind kind)
    {
        var layer = _layer;
        if (layer is null) return;

        var accent = kind switch
        {
            NotifyKind.Success => Green,
            NotifyKind.Error => Red,
            NotifyKind.Warning => Yellow,
            _ => Blue
        };

        var banner = new Border
        {
            Background = new SolidColorBrush(accent),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(14, 9),
            Margin = new Thickness(0, 0, 0, 8),
            MaxWidth = 360,
            MinWidth = 180,
            HorizontalAlignment = HorizontalAlignment.Left,
            BoxShadow = new BoxShadows(new BoxShadow
            {
                Blur = 12, OffsetY = 3, Color = Color.FromArgb(60, 0, 0, 0)
            }),
            Child = new TextBlock
            {
                Text = text,
                Foreground = Brushes.White,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            },
            Opacity = 0,
            RenderTransform = new TranslateTransform(-360, 0)
        };

        // 多条并存时，旧的往上让位（新条插到最前，视觉上从下往上堆）
        layer.Children.Insert(0, banner);
        _active.Add(banner);
        while (_active.Count > 4)
        {
            var oldest = _active[0];
            _active.RemoveAt(0);
            layer.Children.Remove(oldest);
        }

        // 入场：从左滑入 + 淡入（PCL 的"飘过去"）
        Animate(banner, 240, 0, 1, () =>
        {
            // 停留 3.2s 后退场
            DispatcherTimer.RunOnce(() => Dismiss(banner), TimeSpan.FromMilliseconds(3200));
        });
    }

    private void Dismiss(Border banner)
    {
        Animate(banner, 200, -360, 0, () =>
        {
            _layer?.Children.Remove(banner);
            _active.Remove(banner);
        });
    }

    private static void Animate(Border banner, int durationMs, double targetX, double targetOpacity, Action? onDone)
    {
        var transform = (TranslateTransform)banner.RenderTransform!;
        var duration = TimeSpan.FromMilliseconds(durationMs);
        var easing = new CubicEaseOut();

        // X 动画必须跑在 TranslateTransform 本身上（Animatable），
        // 跑在 Banner（Control）上属性系统找不到 Transform 的属性，动画会静默失效。
        var move = new Animation
        {
            Duration = duration,
            Easing = easing,
            Children =
            {
                new KeyFrame { Cue = new Cue(0d), Setters = { new Setter(TranslateTransform.XProperty, transform.X) } },
                new KeyFrame { Cue = new Cue(1d), Setters = { new Setter(TranslateTransform.XProperty, targetX) } }
            }
        };
        var fade = new Animation
        {
            Duration = duration,
            Easing = easing,
            Children =
            {
                new KeyFrame { Cue = new Cue(0d), Setters = { new Setter(Visual.OpacityProperty, banner.Opacity) } },
                new KeyFrame { Cue = new Cue(1d), Setters = { new Setter(Visual.OpacityProperty, targetOpacity) } }
            }
        };

        var moveTask = move.RunAsync(transform);
        var fadeTask = fade.RunAsync(banner);
        _ = System.Threading.Tasks.Task.WhenAll(moveTask, fadeTask).ContinueWith(_ =>
            Dispatcher.UIThread.Post(() => onDone?.Invoke()));
    }
}
