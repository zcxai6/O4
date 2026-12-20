using System;
using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace PCL.Neo.Services;

/// <summary>
/// macOS 系统交通灯（NSWindow.standardWindowButton）精确定位。
///
/// 背景：Avalonia 12 用 Full decorations + ExtendClientAreaToDecorationsHint 把内容
/// 顶到窗口最顶部后，AppKit 仍然按「标准标题栏」的默认高度摆三颗灯，灯的垂直中心
/// 落在约 y≈16，而蓝色导航栏高 48、视觉中心在 y=24 —— 于是看起来「没居中」。
/// ExtendClientAreaTitleBarHeightHint 在 12 里不再挪动交通灯（11 时代才会），
/// 所以只能直接通过 Objective-C runtime 读/写 NSButton 的 frame。
///
/// 只在这个文件里碰 native，出问题删掉调用即可完全回滚，不影响其它逻辑。
/// </summary>
public static class MacTrafficLightHelper
{
    [StructLayout(LayoutKind.Sequential)]
    private struct NSPoint { public double X; public double Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct NSSize { public double Width; public double Height; }

    [StructLayout(LayoutKind.Sequential)]
    private struct NSRect
    {
        public NSPoint Origin;
        public NSSize Size;
    }

    private const string ObjCLib = "/usr/lib/libobjc.A.dylib";

    [DllImport(ObjCLib, EntryPoint = "sel_registerName")]
    private static extern IntPtr Sel(string name);

    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendInt(IntPtr self, IntPtr op, nint arg);

    // arm64：NSRect 返回值由 CLR 通过 x8 隐藏指针接，必须声明为返回类型（不能用 out 参数，
    // 否则参数寄存器错位，读到全 0）。
    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")]
    private static extern NSRect SendRect(IntPtr self, IntPtr op);

    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")]
    private static extern void SendPoint(IntPtr self, IntPtr op, NSPoint pt);

    // NSRect convertRect:toView: —— 把按钮 frame 转到指定 view 坐标系
    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")]
    private static extern NSRect SendRectToView(IntPtr self, IntPtr op, NSRect rect, IntPtr view);

    // NSWindow convertRectToScreen:
    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")]
    private static extern NSRect SendRectToScreen(IntPtr self, IntPtr op, NSRect rect);

    // NSWindowButton 枚举：0=close 1=miniaturize 2=zoom
    private static readonly int[] Buttons = { 0, 1, 2 };

    /// <summary>交通灯信息，坐标以窗口左下为原点（AppKit frame 坐标系）。</summary>
    public readonly record struct LightInfo(string Name, double X, double Y, double W, double H, double WindowH);

    /// <summary>诊断用：底层 native 窗口句柄是否为 0。</summary>
    public static bool HasNativeWindow(Window win) => GetNsWindow(win) != IntPtr.Zero;

    private static IntPtr GetNsWindow(Window win)
    {
        try { return win.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero; }
        catch { return IntPtr.Zero; }
    }

    private static IntPtr StandardButton(IntPtr nsWindow, int index)
        => SendInt(nsWindow, Sel("standardWindowButton:"), index);

    /// <summary>读取三颗灯的当前 frame；窗口不是原生 macOS 窗口时返回空。</summary>
    public static LightInfo[] Read(Window win)
    {
        var nsWindow = GetNsWindow(win);
        if (nsWindow == IntPtr.Zero) return Array.Empty<LightInfo>();

        var winFrame = SendRect(nsWindow, Sel("frame"));
        var frameSel = Sel("frame");
        var result = new LightInfo[3];
        var names = new[] { "close", "min", "zoom" };
        for (var i = 0; i < Buttons.Length; i++)
        {
            var btn = StandardButton(nsWindow, Buttons[i]);
            if (btn == IntPtr.Zero)
            {
                result[i] = new LightInfo(names[i], 0, 0, 0, 0, winFrame.Size.Height);
                continue;
            }
            var r = SendRect(btn, frameSel);
            result[i] = new LightInfo(names[i], r.Origin.X, r.Origin.Y, r.Size.Width, r.Size.Height,
                winFrame.Size.Height);
        }
        return result;
    }

    /// <summary>
    /// 把三颗灯的水平位置保持不动、垂直中心对齐到「距窗口顶部 centerFromTop」。
    ///
    /// 实测标定（2026-12-14，桥 POST 多组 center + 用户截图双向校验，终结反复猜测）：
    /// 用桥设 originY 从 15.2→29.25，灯的屏幕 y 位置斜率恰为 -1 —— 即
    ///   【灯中心距窗口顶 = C - originY】
    /// 用户截图实测（bbox 精确量）：originY=16 时灯中心距窗口顶 4.75px → C=20.75。
    /// 故要让中心距顶 = centerFromTop，取 originY = 20.75 - centerFromTop。
    /// centerFromTop=24 → originY≈-3.25。
    /// 之前 y=16 的"修复"（来自错误的 center-h/2）把灯推到距顶仅 4.75px、上沿切出窗口，
    /// 正是用户截图灯贴顶的根因。
    /// </summary>
    private const double LightOriginBaseline = 20.75;

    public static bool CenterVertically(Window win, double centerFromTop)
    {
        var nsWindow = GetNsWindow(win);
        if (nsWindow == IntPtr.Zero) return false;

        var setOrigin = Sel("setFrameOrigin:");
        var frameSel = Sel("frame");
        foreach (var idx in Buttons)
        {
            var btn = StandardButton(nsWindow, idx);
            if (btn == IntPtr.Zero) continue;
            var r = SendRect(btn, frameSel);
            var y = LightOriginBaseline - centerFromTop;
            SendPoint(btn, setOrigin, new NSPoint { X = r.Origin.X, Y = y });
        }
        return true;
    }

    /// <summary>把 Origin.Y 换算成「视觉中心距顶」，供诊断读数与眼睛一致。</summary>
    public static double VisualCenterFromTop(double originY) => LightOriginBaseline - originY;

    /// <summary>
    /// 终结坐标猜测：用 AppKit convertRectToScreen 读窗口与灯的【屏幕绝对坐标】。
    /// 屏幕坐标原点左下。返回 (windowTopScreenY, lightCenterScreenY, lightH)，
    /// 则「灯中心距窗口顶」= windowTopScreenY - lightCenterScreenY。
    /// </summary>
    public static (double WinTopY, double LightCenterY, double LightH, double OriginY) ReadScreenGeometry(Window win)
    {
        var nsWindow = GetNsWindow(win);
        if (nsWindow == IntPtr.Zero) return (0, 0, 0, 0);
        var frameSel = Sel("frame");
        var toScreen = Sel("convertRectToScreen:");

        var winFrame = SendRect(nsWindow, frameSel);
        var winScreen = SendRectToScreen(nsWindow, toScreen, winFrame);
        var winTop = winScreen.Origin.Y + winScreen.Size.Height;

        var btn = StandardButton(nsWindow, 0);
        if (btn == IntPtr.Zero) return (winTop, 0, 0, 0);
        var btnFrame = SendRect(btn, frameSel);
        var btnScreen = SendRectToScreen(nsWindow, toScreen, btnFrame);
        var center = btnScreen.Origin.Y + btnScreen.Size.Height / 2.0;
        return (winTop, center, btnScreen.Size.Height, btnFrame.Origin.Y);
    }
}
