using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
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

    /// <summary>调试桥用：读当前横幅的不透明度、位移、颜色与实际尺寸，验证是否真的可见。</summary>
    public string DebugState()
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var sb = new System.Text.StringBuilder();
        sb.Append("{\"ok\":true,\"layer\":").Append(_layer is null ? "null" : "\"" + _layer.GetType().Name + "\"")
          .Append(",\"count\":").Append(_active.Count).Append(",\"banners\":[");
        for (var i = 0; i < _active.Count; i++)
        {
            var b = _active[i];
            var x = (b.RenderTransform as TranslateTransform)?.X ?? -999;
            var color = (b.Background as SolidColorBrush)?.Color.ToString() ?? "";
            if (i > 0) sb.Append(',');
            sb.Append("{\"opacity\":").Append(b.Opacity.ToString("F2", inv))
              .Append(",\"x\":").Append(x.ToString("F1", inv))
              .Append(",\"color\":\"").Append(color).Append("\"")
              .Append(",\"bounds\":\"").Append(b.Bounds.Width.ToString("F0", inv)).Append('x')
              .Append(b.Bounds.Height.ToString("F0", inv)).Append("\"}");
        }
        return sb.Append("]}").ToString();
    }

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
        // 用属性过渡而不是 Animation.RunAsync(transform)：后者在 Avalonia 12 会把
        // 目标强转 Visual，TranslateTransform 不是 Visual，直接抛 InvalidCastException，
        // 横幅就永远停在 Opacity=0 / X=-360 —— 用户看到的就是「压根没有通知」。
        banner.Transitions = new Transitions
        {
            new DoubleTransition { Property = Visual.OpacityProperty, Duration = SlideDuration, Easing = new CubicEaseOut() }
        };
        ((TranslateTransform)banner.RenderTransform).Transitions = new Transitions
        {
            new DoubleTransition { Property = TranslateTransform.XProperty, Duration = SlideDuration, Easing = new CubicEaseOut() }
        };

        // 多条并存时从下往上堆（新条在最下）
        layer.Children.Add(banner);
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

    private static readonly TimeSpan SlideDuration = TimeSpan.FromMilliseconds(240);

    /// <summary>直接改属性值触发 Transitions，回调在过渡时长后执行。</summary>
    private static void Animate(Border banner, int durationMs, double targetX, double targetOpacity, Action? onDone)
    {
        var transform = (TranslateTransform)banner.RenderTransform!;
        banner.Opacity = targetOpacity;
        transform.X = targetX;
        if (onDone is not null)
            DispatcherTimer.RunOnce(() => onDone(), TimeSpan.FromMilliseconds(durationMs));
    }
}
