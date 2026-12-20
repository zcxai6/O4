using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace PCL.Neo.Controls;

/// <summary>
/// 皮肤 / 披风 3D 预览（PCL 风格纸娃娃）。对照 HMCL 的 SkinCanvas：
/// 从 64×64 经典皮肤图裁出头/身体的各面，用等距仿射矩阵画成立方体三面，
/// 拖拽可改变朝向（yaw），披风作为独立平面叠在背后。不依赖 3D 引擎。
/// </summary>
public sealed class SkinPreviewControl : Control
{
    public static readonly StyledProperty<string?> SkinPathProperty =
        AvaloniaProperty.Register<SkinPreviewControl, string?>(nameof(SkinPath));
    public static readonly StyledProperty<string?> CapePathProperty =
        AvaloniaProperty.Register<SkinPreviewControl, string?>(nameof(CapePath));

    public string? SkinPath { get => GetValue(SkinPathProperty); set => SetValue(SkinPathProperty, value); }
    public string? CapePath { get => GetValue(CapePathProperty); set => SetValue(CapePathProperty, value); }

    private Bitmap? _skin, _cape;
    private string? _loadedSkin, _loadedCape;
    private double _yaw = 0.55;
    private Point? _dragStart;
    private double _dragYaw;

    static SkinPreviewControl()
    {
        AffectsRender<SkinPreviewControl>(SkinPathProperty, CapePathProperty);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        _dragStart = e.GetPosition(this);
        _dragYaw = _yaw;
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_dragStart is null || !ReferenceEquals(e.Pointer.Captured, this)) return;
        var dx = e.GetPosition(this).X - _dragStart.Value.X;
        _yaw = _dragYaw + dx / 160.0;
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        _dragStart = null;
        e.Pointer.Capture(null);
    }

    public override void Render(DrawingContext ctx)
    {
        LoadImages();
        var w = Bounds.Width; var h = Bounds.Height;
        if (w < 20 || h < 20) return;
        var scale = Math.Min(w / 90.0, h / 150.0);
        var cx = w / 2; var cy = h / 2;
        var turn = Math.Sin(_yaw) * 0.35;

        // 披风（64×32 的 10×16 区域）先画，作为背后平面
        if (_cape is not null)
            using (ctx.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(cx - 18 * scale, cy - 34 * scale)))
                ctx.DrawImage(_cape, new Rect(0, 0, 10, 16), new Rect(0, 0, 10, 16));

        if (_skin is null) return;

        // 头：8×8×8 立方体，三面等距
        var headTop = cy - 62 * scale;
        DrawCube(ctx, _skin, cx - 16 * scale, headTop, 16 * scale,
            new Rect(8, 0, 8, 8), new Rect(8, 8, 8, 8), new Rect(0, 8, 8, 8), turn);

        // 身体：8 宽 × 12 高
        DrawBox(ctx, _skin, cx - 16 * scale, headTop + 16 * scale, 16 * scale, 24 * scale,
            new Rect(20, 16, 8, 12), new Rect(16, 20, 4, 12), turn);

        // 双臂与双腿用正面/侧面贴图铺矩形
        DrawLimb(ctx, _skin, cx - 24 * scale, headTop + 16 * scale, 8 * scale, 24 * scale, new Rect(44, 20, 4, 12), turn);
        DrawLimb(ctx, _skin, cx + 16 * scale, headTop + 16 * scale, 8 * scale, 24 * scale, new Rect(36, 52, 4, 12), turn);
        DrawLimb(ctx, _skin, cx - 16 * scale, headTop + 40 * scale, 8 * scale, 24 * scale, new Rect(4, 20, 4, 12), turn);
        DrawLimb(ctx, _skin, cx + 8 * scale, headTop + 40 * scale, 8 * scale, 24 * scale, new Rect(20, 52, 4, 12), turn);
    }

    private static void DrawCube(DrawingContext ctx, Bitmap img, double x, double y, double size,
        Rect top, Rect front, Rect side, double turn)
    {
        var h = size * 0.5;
        using (ctx.PushTransform(new Matrix(1, 0.5, -1, 0.5, x + size / 2, y)))
            ctx.DrawImage(img, top, new Rect(0, 0, size, size));
        using (ctx.PushTransform(new Matrix(1, turn * 0.3, 0, 1, x, y + h)))
            ctx.DrawImage(img, front, new Rect(0, 0, size, size));
        using (ctx.PushTransform(new Matrix(1, -turn * 0.3, 0, 1, x + size, y + h)))
            ctx.DrawImage(img, side, new Rect(0, 0, size * 0.5, size));
    }

    private static void DrawBox(DrawingContext ctx, Bitmap img, double x, double y, double w, double h,
        Rect front, Rect side, double turn)
    {
        using (ctx.PushTransform(new Matrix(1, turn * 0.15, 0, 1, x, y)))
            ctx.DrawImage(img, front, new Rect(0, 0, w, h));
        using (ctx.PushTransform(new Matrix(1, -turn * 0.15, 0, 1, x + w, y)))
            ctx.DrawImage(img, side, new Rect(0, 0, w * 0.25, h));
    }

    private static void DrawLimb(DrawingContext ctx, Bitmap img, double x, double y, double w, double h,
        Rect src, double turn)
    {
        using (ctx.PushTransform(new Matrix(1, turn * 0.1, 0, 1, x, y)))
            ctx.DrawImage(img, src, new Rect(0, 0, w, h));
    }

    private void LoadImages()
    {
        if (_loadedSkin != SkinPath)
        {
            _skin?.Dispose(); _skin = null; _loadedSkin = SkinPath;
            if (!string.IsNullOrWhiteSpace(SkinPath) && System.IO.File.Exists(SkinPath))
                try { _skin = new Bitmap(SkinPath); } catch { }
        }
        if (_loadedCape != CapePath)
        {
            _cape?.Dispose(); _cape = null; _loadedCape = CapePath;
            if (!string.IsNullOrWhiteSpace(CapePath) && System.IO.File.Exists(CapePath))
                try { _cape = new Bitmap(CapePath); } catch { }
        }
    }
}
