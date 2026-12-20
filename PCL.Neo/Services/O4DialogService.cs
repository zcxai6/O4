using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using PCL.Neo.Controls;

namespace PCL.Neo.Services;

/// <summary>弹窗请求：标题、正文、按钮文字（1~3 个）、是否警告态。</summary>
public sealed record DialogRequest(string Title, string Text, string[] Buttons, bool IsWarn = false, string Key = "")
{
    public static DialogRequest Ok(string title, string text, bool warn = false) =>
        new(title, text, ["确定"], warn);

    public static DialogRequest OkCancel(string title, string text, bool warn = false) =>
        new(title, text, ["确定", "取消"], warn);
}

/// <summary>
/// 弹窗系统。还原 PCL-CE 的 MyMsgDialogBase / DialogService：
/// 全屏模态遮罩 + 居中卡片（标题、分隔线、正文滚动区、按钮行），排队派发，
/// ShowAsync 等待用户点按钮后返回按钮文字，支持 ESC 关闭。
/// 视觉在 C# 里构建，与 PCL-CE 的做法一致。
/// </summary>
public sealed class O4DialogService
{
    private Panel? _layer;
    private readonly Queue<(DialogRequest Request, TaskCompletionSource<string> Tcs)> _queue = new();
    private bool _showing;
    private Action<string>? _closeCurrent;
    private string _currentKey = "";

    public void Attach(Panel layer)
    {
        _layer = layer;
        // 窗口 Loaded 之前发出的弹窗请求会留在队列里，这里补派发，
        // 否则调用方 await ShowAsync 会一直挂起。
        _ = DrainAsync();
    }

    /// <summary>按 Key 关闭当前显示的弹窗（比如登录成功后自动收起设备码弹窗）。只作用于当前那一个。</summary>
    public void CloseByKey(string key)
    {
        if (string.IsNullOrEmpty(key) || _currentKey != key) return;
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => CloseByKey(key));
            return;
        }
        _closeCurrent?.Invoke("");
    }

    /// <summary>显示弹窗并等待用户选择，返回按下的按钮文字（关闭时返回空串）。</summary>
    public Task<string> ShowAsync(DialogRequest request)
    {
        var tcs = new TaskCompletionSource<string>();
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Enqueue(request, tcs));
            return tcs.Task;
        }
        Enqueue(request, tcs);
        return tcs.Task;
    }

    private void Enqueue(DialogRequest request, TaskCompletionSource<string> tcs)
    {
        _queue.Enqueue((request, tcs));
        _ = DrainAsync();
    }

    private async Task DrainAsync()
    {
        if (_showing) return;
        _showing = true;
        try
        {
            while (_queue.Count > 0 && _layer is not null)
            {
                var (request, tcs) = _queue.Dequeue();
                var result = await PresentAsync(request);
                tcs.TrySetResult(result);
            }
        }
        finally
        {
            _showing = false;
        }
    }

    private Task<string> PresentAsync(DialogRequest request)
    {
        var layer = _layer!;
        var tcs = new TaskCompletionSource<string>();

        var accent = request.IsWarn
            ? Color.FromRgb(0xD6, 0x3B, 0x3B)
            : Color.FromRgb(0x13, 0x70, 0xF3);

        var title = new TextBlock
        {
            Text = request.Title,
            FontSize = 18,
            FontWeight = FontWeight.Bold,
            Foreground = new SolidColorBrush(accent),
            Margin = new Thickness(0, 0, 0, 10)
        };
        var line = new Border
        {
            Height = 2,
            Background = new SolidColorBrush(accent),
            Margin = new Thickness(0, 0, 0, 12)
        };
        var body = new ScrollViewer
        {
            MaxHeight = 320,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = new TextBlock
            {
                Text = request.Text,
                FontSize = 13,
                Foreground = new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x33)),
                TextWrapping = TextWrapping.Wrap
            }
        };

        var buttonRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(0, 16, 0, 0)
        };

        void Close(string result)
        {
            if (tcs.Task.IsCompleted) return;
            layer.Children.Clear();
            layer.IsVisible = false;
            _closeCurrent = null;
            _currentKey = "";
            tcs.TrySetResult(result);
        }
        _closeCurrent = Close;
        _currentKey = request.Key;

        for (var i = 0; i < request.Buttons.Length && i < 3; i++)
        {
            var text = request.Buttons[i];
            var btn = new MyButton
            {
                Width = 96,
                Height = 32,
                Text = text,
                ColorType = i == 0 ? MyButton.ColorState.Highlight : MyButton.ColorState.Normal
            };
            btn.Click += (_, _) => Close(text);
            buttonRow.Children.Add(btn);
        }

        var card = new Border
        {
            Width = 440,
            Background = Brushes.White,
            CornerRadius = new CornerRadius(8),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xDD, 0xDD, 0xDD)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(22, 18, 22, 18),
            BoxShadow = new BoxShadows(new BoxShadow
            {
                Blur = 32, OffsetY = 8, Color = Color.FromArgb(85, 0, 0, 0)
            }),
            Child = new StackPanel { Children = { title, line, body, buttonRow } }
        };

        var overlay = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)),
            Child = card,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        card.HorizontalAlignment = HorizontalAlignment.Center;
        card.VerticalAlignment = VerticalAlignment.Center;
        overlay.PointerPressed += (_, _) => { /* 模态：点遮罩不关闭，避免误触 */ };

        layer.Children.Clear();
        layer.Children.Add(overlay);
        layer.IsVisible = true;

        // ESC 关闭（等同取消 / 最后一个按钮）
        void OnKeyDown(object? s, Avalonia.Input.KeyEventArgs e)
        {
            if (e.Key != Avalonia.Input.Key.Escape) return;
            e.Handled = true;
            if (s is Window w) w.KeyDown -= OnKeyDown;
            Close("");
        }
        var window = TopLevel.GetTopLevel(layer) as Window;
        window?.KeyDown += OnKeyDown;
        tcs.Task.ContinueWith(_ =>
        {
            if (window is not null)
                Dispatcher.UIThread.Post(() => window.KeyDown -= OnKeyDown);
        });

        return tcs.Task;
    }
}
