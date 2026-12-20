using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using CommunityToolkit.Mvvm.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using PCL.Neo.Models;
using PCL.Neo.Services;
using PCL.Neo.Views;
using System;
using System.Globalization;

namespace PCL.Neo.Helpers;

/// <summary>
/// 主题引擎。3(b) 之后所有外观项都由 LauncherSettings 驱动，改设置即时生效、不需要重启。
/// 顺序固定：Refresh 先算基础色板，ApplyCustomization 再覆盖自定义项 ——
/// 顺序反了自定义色会被基础色板冲掉。
/// </summary>
public class ThemeHelper
{
    private readonly MainWindow _mainWindow;
    private readonly LauncherSettings? _settings;
    private readonly FontFamily _defaultFontFamily;

    /// <summary>供其它 ViewModel 主动刷新（一般不需要：设置变更会自动触发）。</summary>
    public static ThemeHelper? Instance { get; private set; }

    /// <summary>全局字号资源覆盖的原始字号表；缩放由 Settings.FontSizeScale 决定。</summary>
    private static readonly int[] BaseFontSizes = [10, 11, 12, 13, 14, 15, 16, 17, 23];

    /// <summary>PCL2 蓝：提纲验收指定的顶栏默认色 #1370F3。</summary>
    public static readonly Color DefaultAccent = Color.FromRgb(0x13, 0x70, 0xF3);

    /// <summary>默认色相；用户拖动色相条后不再套用固定色值。</summary>
    public const int DefaultHue = 214;

    public static MyColor Color1 { get; set; } = new(52, 61, 74);
    public static MyColor Color2 { get; set; } = new(11, 91, 203);
    public static MyColor Color3 { get; set; } = new(19, 112, 243);
    public static MyColor Color4 { get; set; } = new(72, 144, 245);
    public static MyColor Color5 { get; set; } = new(150, 192, 249);
    public static MyColor Color6 { get; set; } = new(213, 230, 253);
    public static MyColor Color7 { get; set; } = new(222, 236, 253);
    public static MyColor Color8 { get; set; } = new(234, 242, 254);
    public static MyColor ColorBg0 { get; set; } = new(150, 192, 249);
    public static MyColor ColorBg1 { get; set; } = new(190, Color7);
    public static MyColor ColorGray1 { get; set; } = new(64, 64, 64);
    public static MyColor ColorGray2 { get; set; } = new(115, 115, 115);
    public static MyColor ColorGray3 { get; set; } = new(140, 140, 140);
    public static MyColor ColorGray4 { get; set; } = new(166, 166, 166);
    public static MyColor ColorGray5 { get; set; } = new(204, 204, 204);
    public static MyColor ColorGray6 { get; set; } = new(235, 235, 235);
    public static MyColor ColorGray7 { get; set; } = new(240, 240, 240);
    public static MyColor ColorGray8 { get; set; } = new(245, 245, 245);
    public static MyColor ColorSemiTransparent { get; set; } = new(1, Color8);

    private int _colorSat = 65, _colorLightAdjust = 10;

    public ThemeHelper(MainWindow mainWindow)
    {
        _mainWindow = mainWindow;
        _settings = Ioc.Default.GetService<LauncherSettings>();
        // 记下 XAML 里的初始字体：用户清空自定义字体时精确还原，不猜系统默认族名
        _defaultFontFamily = mainWindow.FontFamily;
        Instance = this;

        Application.Current!.ActualThemeVariantChanged += (sender, _) =>
        {
            var themeVariant = ((IThemeVariantHost)sender!).ActualThemeVariant;
            Refresh(themeVariant);
        };

        if (_settings is not null)
            _settings.PropertyChanged += OnSettingsChanged;
    }

    private void OnSettingsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(LauncherSettings.ThemeHue):
                // 色相变了要重算整套色板，不只是顶栏
                Refresh(Application.Current?.ActualThemeVariant ?? ThemeVariant.Light);
                break;
            case nameof(LauncherSettings.AccentColorHex):
            case nameof(LauncherSettings.BackgroundColorHex):
            case nameof(LauncherSettings.FontFamilyName):
            case nameof(LauncherSettings.FontSizeScale):
                ApplyCustomization();
                break;
        }
    }

    public void Refresh(ThemeVariant themeVariant)
    {
        var hue = _settings?.ThemeHue ?? DefaultHue;

        // 主题色板（HSL 重算）。默认色相下 Color3 固定为 #1370F3，
        // 保证 XAML 里引用 ColorBrush3 的控件与顶栏是同一个蓝，不因 HSL 取整偏色。
        Color1 = MyColor.FromHsl2(hue, _colorSat * 0.2, 25 + _colorLightAdjust * 0.3);
        Color2 = MyColor.FromHsl2(hue, _colorSat, 45 + _colorLightAdjust);
        Color3 = hue == DefaultHue ? new MyColor(19, 112, 243) : MyColor.FromHsl2(hue, _colorSat, 55 + _colorLightAdjust);
        Color4 = MyColor.FromHsl2(hue, _colorSat, 65 + _colorLightAdjust);
        Color5 = MyColor.FromHsl2(hue, _colorSat, 80 + _colorLightAdjust * 0.4);
        Color6 = MyColor.FromHsl2(hue, _colorSat, 91 + _colorLightAdjust * 0.1);
        Color7 = MyColor.FromHsl2(hue, _colorSat, 95);
        Color8 = MyColor.FromHsl2(hue, _colorSat, 97);
        ColorBg0 = Color4 * 0.4 + Color5 * 0.4 + ColorGray4 * 0.2;
        ColorBg1 = new MyColor(190, Color7);
        ColorSemiTransparent = new MyColor(1, Color8);

        if (Application.Current is not null)
        {
            var res = Application.Current.Resources;
            res["ColorBrush1"] = new SolidColorBrush(Color1);
            res["ColorBrush2"] = new SolidColorBrush(Color2);
            res["ColorBrush3"] = new SolidColorBrush(Color3);
            res["ColorBrush4"] = new SolidColorBrush(Color4);
            res["ColorBrush5"] = new SolidColorBrush(Color5);
            res["ColorBrush6"] = new SolidColorBrush(Color6);
            res["ColorBrush7"] = new SolidColorBrush(Color7);
            res["ColorBrush8"] = new SolidColorBrush(Color8);
            res["ColorBrushBg0"] = new SolidColorBrush(ColorBg0);
            res["ColorBrushBg1"] = new SolidColorBrush(ColorBg1);
            // 选中态的淡蓝晕染：主题色低透明度，跟着 ThemeHue 走
            res["ColorBrush3Glow"] = new SolidColorBrush((Color)new MyColor(64, Color3));
            res["ColorBrush3GlowStrong"] = new SolidColorBrush((Color)new MyColor(112, Color3));

            res["ColorObject1"] = (Color)Color1;
            res["ColorObject2"] = (Color)Color2;
            res["ColorObject3"] = (Color)Color3;
            res["ColorObject4"] = (Color)Color4;
            res["ColorObject5"] = (Color)Color5;
            res["ColorObject6"] = (Color)Color6;
            res["ColorObject7"] = (Color)Color7;
            res["ColorObject8"] = (Color)Color8;
            res["ColorObjectBg0"] = (Color)ColorBg0;
            res["ColorObjectBg1"] = (Color)ColorBg1;
        }

        double lightAdjust = themeVariant == ThemeVariant.Dark ? 0.1 : 1;

        // 默认背景：跟随主题色的柔和渐变（枫叶贴图已移除）
        var brushBackground = new LinearGradientBrush
        {
            EndPoint = new RelativePoint(0.1, 1, RelativeUnit.Relative),
            StartPoint = new RelativePoint(0.9, 0, RelativeUnit.Relative)
        };
        brushBackground.GradientStops.Add(new GradientStop
        {
            Offset = -0.1,
            Color = MyColor.FromHsl2(hue - 20, Math.Min(60, _colorSat) * 0.5, 80 * lightAdjust)
        });
        brushBackground.GradientStops.Add(new GradientStop
        {
            Offset = 0.4,
            Color = MyColor.FromHsl2(hue, _colorSat * 0.9, 90 * lightAdjust)
        });
        brushBackground.GradientStops.Add(new GradientStop
        {
            Offset = 1.1,
            Color = MyColor.FromHsl2(hue + 20, Math.Min(60, _colorSat) * 0.5, 80 * lightAdjust)
        });
        _mainWindow.MainBorder.Background = brushBackground;

        // 自定义项必须在基础色板之后应用
        ApplyCustomization();
    }

    /// <summary>3(b)：把设置里的自定义外观覆盖到窗口与全局资源上。</summary>
    public void ApplyCustomization()
    {
        if (_settings is null) return;
        var res = Application.Current?.Resources;
        if (res is null) return;

        // 顶栏：纯色。默认色相精确对齐 #1370F3；调过色相按 HSL 生成；填了 HEX 以 HEX 为准。
        var accent = ParseHex(_settings.AccentColorHex)
                     ?? (_settings.ThemeHue == DefaultHue
                         ? DefaultAccent
                         : (Color)MyColor.FromHsl2(_settings.ThemeHue, _colorSat, 45 + _colorLightAdjust));
        _mainWindow.NavBackgroundBorder.Background = new SolidColorBrush(accent);
        res["ColorBrush3"] = new SolidColorBrush(accent);
        res["ColorObject3"] = accent;
        // 自定义强调色时，选中晕染也跟着换成同一个色的低透明度版本
        res["ColorBrush3Glow"] = new SolidColorBrush(Color.FromArgb(64, accent.R, accent.G, accent.B));
        res["ColorBrush3GlowStrong"] = new SolidColorBrush(Color.FromArgb(112, accent.R, accent.G, accent.B));

        // 背景：填了 HEX 就用纯色，留空保留上面的渐变
        var bg = ParseHex(_settings.BackgroundColorHex);
        if (bg is { } c) _mainWindow.MainBorder.Background = new SolidColorBrush(c);

        // 窗口标题固定由 XAML 的 Title="O4" 决定，不再提供改名设置。

        // 字体族：FontFamily 是继承属性，挂在窗口根上即可覆盖所有未显式指定的控件。
        // 日志 / 协议等处显式写了等宽字体，属于刻意保留，不被全局字体覆盖。
        _mainWindow.FontFamily = string.IsNullOrWhiteSpace(_settings.FontFamilyName)
            ? _defaultFontFamily
            : new FontFamily(_settings.FontFamilyName.Trim());

        // 字号：所有页面引用 {DynamicResource FontSizeN}，这里按缩放系数统一改资源值，
        // 不写死到任何控件，改一次全应用生效。
        var scale = Math.Clamp(_settings.FontSizeScale, 0.8, 1.4);
        foreach (var n in BaseFontSizes)
            res["FontSize" + n.ToString(CultureInfo.InvariantCulture)] = Math.Round(n * scale, 1);
    }

    /// <summary>解析 #RRGGBB / RRGGBB；非法输入返回 null，不抛异常。</summary>
    private static Color? ParseHex(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        var s = hex.Trim();
        if (s.StartsWith('#')) s = s[1..];
        if (s.Length != 6) return null;
        if (!byte.TryParse(s[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r) ||
            !byte.TryParse(s[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g) ||
            !byte.TryParse(s[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
            return null;
        return Color.FromRgb(r, g, b);
    }
}
