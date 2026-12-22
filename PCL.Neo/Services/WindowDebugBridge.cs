using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace PCL.Neo.Services;

/// <summary>
/// 窗口调试桥（127.0.0.1:7323，仅本机）：在 C# 主进程内直接操作 Avalonia 窗口。
/// 7322 的 pclmcp 是独立 C++ 进程，碰不到窗口对象，所以窗口相关的探针放这里。
///
/// GET  /state              -> 窗口尺寸/位置/CanResize/WindowState + 八个拖拽 Border 的命中状态
/// POST /resize {"w":900,"h":600}  -> 直接设置窗口尺寸（验证窗口本身能否缩放）
/// POST /drag {"edge":"East","dx":100} -> 构造合成 PointerPressed 调 BeginResizeDrag
/// </summary>
public sealed class WindowDebugBridge : IDisposable
{
    private readonly Func<Window?> _getWindow;
    private readonly Action<string> _log;
    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _loop;

    public const int Port = 7323;

    public WindowDebugBridge(Func<Window?> getWindow, Action<string> log)
    {
        _getWindow = getWindow;
        _log = log;
    }

    public void Start()
    {
        try
        {
            _listener = new HttpListener();
            _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
            _listener.Start();
            _cts = new CancellationTokenSource();
            _loop = Task.Run(() => LoopAsync(_cts.Token));
            _log($"[WindowDebug] 窗口调试桥已启动 http://127.0.0.1:{Port}");
        }
        catch (Exception ex)
        {
            _log("[WindowDebug] 启动失败：" + ex.Message);
        }
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener is not null && _listener.IsListening)
        {
            HttpListenerContext ctx;
            try { ctx = await _listener.GetContextAsync().WaitAsync(ct); }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { _log("[WindowDebug] accept 失败：" + ex.Message); break; }

            _ = Task.Run(() => Handle(ctx));
        }
    }

    private void Handle(HttpListenerContext ctx)
    {
        try
        {
            var path = ctx.Request.Url?.AbsolutePath ?? "/";
            string body;
            if (ctx.Request.HttpMethod == "POST")
            {
                using var r = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                body = r.ReadToEnd();
            }
            else body = "";

            var result = Dispatch(path, ctx.Request.HttpMethod, body);
            var bytes = Encoding.UTF8.GetBytes(result);
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "application/json; charset=utf-8";
            ctx.Response.ContentLength64 = bytes.Length;
            ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
        }
        catch (Exception ex)
        {
            _log("[WindowDebug] handle 错误: " + ex);
            var bytes = Encoding.UTF8.GetBytes("{\"ok\":false,\"error\":\"" + Esc(ex.Message) + "\"}");
            ctx.Response.StatusCode = 500;
            ctx.Response.ContentLength64 = bytes.Length;
            ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
        }
        finally
        {
            try { ctx.Response.OutputStream.Close(); } catch { }
        }
    }

    private string Dispatch(string path, string method, string body)
    {
        _log("[WindowDebug] req " + method + " " + path);
        _log("[WindowDebug] req " + method + " " + path);
        var win = _getWindow();
        if (win is null) return "{\"ok\":false,\"error\":\"主窗口尚未创建\"}";

        // UI 线程外不能直接碰 Avalonia 对象：统一 Dispatch 到 UI 线程
        return Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
        {
            switch (path)
            {
                case "/state": return State(win);
                case "/resize":
                {
                    var d = Parse(body);
                    var w = Num(d, "w"); var h = Num(d, "h");
                    if (w is null && h is null) return "{\"ok\":false,\"error\":\"需要 w 或 h\"}";
                    if (w is not null) win.Width = w.Value;
                    if (h is not null) win.Height = h.Value;
                    return State(win);
                }
                case "/decorations":
                {
                    var d = Parse(body);
                    var name = d.TryGetValue("value", out var v) ? v.ToString() : "";
                    if (!Enum.TryParse<WindowDecorations>(name, true, out var dec))
                        return "{\"ok\":false,\"error\":\"无效 decorations\"}";
                    win.SystemDecorations = dec;
                    win.WindowDecorations = dec;
                    return State(win);
                }
                case "/layout":
                {
                    // 诊断：左栏宽度 + 两个导航控件里的 ContentPresenter / 卡片数量（验证果冻动画目标）
                    var lch = win.FindControl<Control>("LeftColumnHost");
                    var left = win.FindControl<Control>("LeftNavigationControl");
                    var right = win.FindControl<Control>("RightNavigationControl");
                    var sb1 = new StringBuilder("{\"ok\":true,");
                    sb1.Append("\"leftWidth\":").Append(lch is null ? -1 : Num(lch.Bounds.Width));
                    sb1.Append(",\"leftWidthProp\":").Append(lch is null ? -1 : Num(lch.Width));
                    var leftCc = left as Avalonia.Controls.ContentControl;
                    var rightCc = right as Avalonia.Controls.ContentControl;
                    sb1.Append(",\"leftPresenterChild\":\"").Append(Esc(leftCc?.Presenter?.Child?.GetType().Name ?? "null")).Append('"');
                    sb1.Append(",\"rightPresenterChild\":\"").Append(Esc(rightCc?.Presenter?.Child?.GetType().Name ?? "null")).Append('"');
                    foreach (var pair in new[] { ("left", left), ("right", right) })
                    {
                        var cps = pair.Item2?.GetVisualDescendants()
                            .OfType<Avalonia.Controls.Presenters.ContentPresenter>().ToList()
                            ?? new List<Avalonia.Controls.Presenters.ContentPresenter>();
                        sb1.Append(",\"").Append(pair.Item1).Append("Presenters\":").Append(cps.Count);
                        sb1.Append(",\"").Append(pair.Item1).Append("Children\":[");
                        for (var i = 0; i < cps.Count; i++)
                        {
                            if (i > 0) sb1.Append(',');
                            var child = cps[i].Child;
                            sb1.Append('"').Append(Esc(child?.GetType().Name ?? "null")).Append('"');
                        }
                        sb1.Append(']');
                    }
                    sb1.Append('}');
                    return sb1.ToString();
                }
                case "/login":
                {
                    var log = CommunityToolkit.Mvvm.DependencyInjection.Ioc.Default.GetService<LogService>();
                    CommunityToolkit.Mvvm.DependencyInjection.Ioc.Default.GetService<MicrosoftLoginService>()
                        ?.StartLogin(msg => log?.Info(msg));
                    return "{\"ok\":true,\"login\":\"started\"}";
                }
                case "/ext":
                {
                    if (method == "POST")
                    {
                        var d = Parse(body);
                        var cat = d.TryGetValue("category", out var c) && c.ValueKind == System.Text.Json.JsonValueKind.Number
                            ? c.GetInt32() : 22;
                        CommunityToolkit.Mvvm.DependencyInjection.Ioc.Default.GetService<SetupSession>()
                            !.Category = cat;
                    }
                    var session = CommunityToolkit.Mvvm.DependencyInjection.Ioc.Default.GetService<SetupSession>();
                    var panel = win.GetVisualDescendants().OfType<Control>()
                        .FirstOrDefault(c => c.Name == "ExtensionsPanel");
                    var caps = win.FindControl<Control>("NavCapsule");
                    return "{\"ok\":true,\"category\":" + (session?.Category ?? -1)
                           + ",\"panel\":\"" + (panel is null ? "null" : panel.GetType().Name) + "\""
                           + ",\"visible\":" + (panel?.IsVisible == true ? "true" : "false")
                           + ",\"capsule\":" + (caps is null ? "false" : "true") + "}";
                }
                case "/capsule":
                {
                    var cap = win.FindControl<Control>("NavCapsule");
                    if (cap is null) return "{\"ok\":false,\"error\":\"no capsule\"}";
                    var x = (cap.RenderTransform as Avalonia.Media.TranslateTransform)?.X ?? -999;
                    return "{\"ok\":true,\"opacity\":" + Num(cap.Opacity) + ",\"width\":" + Num(cap.Width)
                           + ",\"x\":" + Num(x) + "}";
                }
                case "/nav":
                {
                    // 诊断：切到指定主页面 tag=1首页 2下载 3联机 4设置 5更多
                    var d = Parse(body);
                    var tag = d.TryGetValue("tag", out var t) && t.ValueKind == System.Text.Json.JsonValueKind.Number
                        ? t.GetInt32() : 2;
                    var vm = win.DataContext as ViewModels.MainWindowViewModel;
                    if (vm is null) return "{\"ok\":false,\"error\":\"no vm\"}";
                    _ = vm.Navigate(tag);
                    return "{\"ok\":true,\"nav\":" + tag + "}";
                }
                case "/geom":
                {
                    // 诊断：左栏/右栏/右栏内容根的真实 Bounds，定位「左偏」
                    static string B(Avalonia.Controls.Control? c) => c is null
                        ? "null"
                        : $"{{\"x\":{Num(c.Bounds.X)},\"y\":{Num(c.Bounds.Y)},\"w\":{Num(c.Bounds.Width)},\"h\":{Num(c.Bounds.Height)}}}";
                    var lch = win.FindControl<Control>("LeftColumnHost");
                    var right = win.FindControl<Control>("RightNavigationControl") as Avalonia.Controls.ContentControl;
                    var view = right?.Presenter?.Child as Control;
                    // 右栏页面里的第一个有 Margin 的 Grid（DownloadSubView 的内容根）
                    Control? rootGrid = null;
                    if (view is not null)
                        rootGrid = view.GetVisualDescendants().OfType<Grid>()
                            .FirstOrDefault(g => g.Margin.Left > 0);
                    var sb = new StringBuilder("{\"ok\":true");
                    sb.Append(",\"windowW\":").Append(Num(win.Bounds.Width));
                    sb.Append(",\"leftHost\":").Append(B(lch));
                    sb.Append(",\"right\":").Append(B(right));
                    sb.Append(",\"rightView\":").Append(B(view));
                    sb.Append(",\"rightRootGrid\":").Append(B(rootGrid));
                    sb.Append(",\"rootMarginL\":").Append(rootGrid is null ? -1 : Num(rootGrid.Margin.Left));
                    sb.Append('}');
                    return sb.ToString();
                }
                case "/probe":
                {
                    // 深度诊断：右栏所有 TextBlock 的 Bounds + Composition Scale/Opacity，定位「左偏」
                    var right = win.FindControl<Control>("RightNavigationControl");
                    var vm = win.DataContext as ViewModels.MainWindowViewModel;
                    var sb = new StringBuilder("{\"ok\":true");
                    sb.Append(",\"subVm\":\"").Append(Esc(vm?.CurrentSubViewModel?.GetType().Name ?? "null")).Append('"');
                    sb.Append(",\"texts\":[");
                    var tbs = right?.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().ToList()
                              ?? new List<Avalonia.Controls.TextBlock>();
                    for (var i = 0; i < tbs.Count && i < 40; i++)
                    {
                        if (i > 0) sb.Append(',');
                        var tb = tbs[i];
                        var vis = Avalonia.Rendering.Composition.ElementComposition.GetElementVisual(tb);
                        sb.Append("{\"t\":\"").Append(Esc(tb.Text ?? "")).Append('"');
                        sb.Append(",\"x\":").Append(Num(tb.Bounds.X));
                        sb.Append(",\"y\":").Append(Num(tb.Bounds.Y));
                        sb.Append(",\"w\":").Append(Num(tb.Bounds.Width));
                        sb.Append(",\"op\":").Append(vis is null ? -1 : Num(vis.Opacity));
                        sb.Append(",\"sx\":").Append(vis is null ? -1 : Num(vis.Scale.X));
                        sb.Append('}');
                    }
                    sb.Append("]}");
                    return sb.ToString();
                }
                case "/trafficlight":
                {
                    // GET 无 body：读三颗系统灯的 frame；POST {"center":24}：把灯垂直中心对齐到距顶 24
                    if (method == "POST")
                    {
                        var d = Parse(body);
                        var center = Num(d, "center") ?? 24;
                        var ok = OperatingSystem.IsMacOS() && MacTrafficLightHelper.CenterVertically(win, center);
                        return "{\"ok\":" + (ok ? "true" : "false") + ",\"center\":" + Num(center) + "}";
                    }
                    var lights = OperatingSystem.IsMacOS()
                        ? MacTrafficLightHelper.Read(win)
                        : Array.Empty<MacTrafficLightHelper.LightInfo>();
                    var hasNative = OperatingSystem.IsMacOS() && MacTrafficLightHelper.HasNativeWindow(win);
                    var sg = OperatingSystem.IsMacOS()
                        ? MacTrafficLightHelper.ReadScreenGeometry(win)
                        : (0, 0, 0, 0);
                    var sb0 = new StringBuilder("{\"ok\":true,\"hasNativeWindow\":")
                        .Append(hasNative ? "true" : "false")
                        .Append(",\"screenWinTop\":").Append(Num(sg.WinTopY))
                        .Append(",\"screenLightCenter\":").Append(Num(sg.LightCenterY))
                        .Append(",\"screenLightH\":").Append(Num(sg.LightH))
                        .Append(",\"distFromTop\":").Append(Num(sg.WinTopY - sg.LightCenterY))
                        .Append(",\"originY\":").Append(Num(sg.OriginY))
                        .Append(",\"lights\":[");
                    for (var i = 0; i < lights.Length; i++)
                    {
                        var l = lights[i];
                        if (i > 0) sb0.Append(',');
                        sb0.Append("{\"name\":\"").Append(l.Name).Append("\",\"x\":").Append(Num(l.X))
                           .Append(",\"y\":").Append(Num(l.Y)).Append(",\"w\":").Append(Num(l.W))
                           .Append(",\"h\":").Append(Num(l.H)).Append(",\"windowH\":").Append(Num(l.WindowH))
                           .Append(",\"centerFromTop\":").Append(Num(MacTrafficLightHelper.VisualCenterFromTop(l.Y))).Append('}');
                    }
                    sb0.Append("]}");
                    return sb0.ToString();
                }
                case "/notify":
                {
                    if (method == "GET")
                        return CommunityToolkit.Mvvm.DependencyInjection.Ioc.Default.GetService<NotifyService>()
                            ?.DebugState() ?? "{\"ok\":false,\"error\":\"NotifyService 未注册\"}";
                    var d = Parse(body);
                    var kindName = d.TryGetValue("kind", out var k) ? k.ToString() : "Error";
                    if (!Enum.TryParse<NotifyKind>(kindName, true, out var kind))
                        return "{\"ok\":false,\"error\":\"无效 kind\"}";
                    var text = d.TryGetValue("text", out var t) ? t.ToString() : "调试通知";
                    CommunityToolkit.Mvvm.DependencyInjection.Ioc.Default.GetService<NotifyService>()
                        ?.Show(text, kind);
                    return "{\"ok\":true,\"kind\":\"" + Esc(kind.ToString()) + "\"}";
                }
                case "/drag":
                {
                    var d = Parse(body);
                    var edgeName = d.TryGetValue("edge", out var e) ? e.ToString() : "";
                    if (!Enum.TryParse<WindowEdge>(edgeName, true, out var edge))
                        return "{\"ok\":false,\"error\":\"无效 edge: " + Esc(edgeName) + "\"}";

                    // 构造合成 PointerPressed（BeginResizeDrag 需要它）
                    var props = new PointerPointProperties(
                        RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
                    var pointer = new Pointer(1, PointerType.Mouse, true);
                    var args = new PointerPressedEventArgs(
                        win, pointer, win, new Point(10, 10), 0, props, KeyModifiers.None, 1);
                    win.BeginResizeDrag(edge, args);
                    return "{\"ok\":true,\"edge\":\"" + Esc(edgeName) + "\",\"note\":\"BeginResizeDrag called\"}";
                }
                default:
                    return "{\"ok\":false,\"error\":\"未知路径 " + Esc(path) + "\"}";
            }
        }).GetAwaiter().GetResult();
    }

    private static string State(Window win)
    {
        var names = new[] { "TopLeft", "TopRight", "BottomLeft", "BottomRight", "Top", "Right", "Bottom", "Left" };
        var sb = new StringBuilder();
        sb.Append("{\"ok\":true,");
        sb.Append("\"width\":").Append(Num(win.Width)).Append(',');
        sb.Append("\"height\":").Append(Num(win.Height)).Append(',');
        sb.Append("\"bounds\":\"").Append(Esc($"{win.Bounds.Width:F1}x{win.Bounds.Height:F1}")).Append("\",");
        sb.Append("\"position\":\"").Append(Esc(win.Position.ToString())).Append("\",");
        sb.Append("\"canResize\":").Append(win.CanResize ? "true" : "false").Append(',');
        sb.Append("\"windowState\":\"").Append(Esc(win.WindowState.ToString())).Append("\",");
        sb.Append("\"systemDecorations\":\"").Append(Esc(win.SystemDecorations.ToString())).Append("\",");
        sb.Append("\"borders\":[");
        for (var i = 0; i < names.Length; i++)
        {
            var c = win.FindControl<Control>(names[i]);
            if (i > 0) sb.Append(',');
            sb.Append("{\"name\":\"").Append(names[i]).Append('"');
            sb.Append(",\"found\":").Append(c is not null ? "true" : "false");
            sb.Append(",\"visible\":").Append(c?.IsVisible is true ? "true" : "false");
            sb.Append(",\"hitTest\":").Append(c?.IsHitTestVisible is true ? "true" : "false");
            sb.Append(",\"z\":").Append(c is null ? "-1" : Num(c.GetValue(Avalonia.Controls.Panel.ZIndexProperty)));
            sb.Append(",\"bounds\":\"").Append(c is null ? "" : Esc($"{c.Bounds.Width:F1}x{c.Bounds.Height:F1}")).Append('"');
            sb.Append(",\"hasBrush\":").Append(c is Border b && b.Background is not null ? "true" : "false");
            sb.Append('}');
        }
        sb.Append("]}");
        return sb.ToString();
    }

    private static string Num(double d) => d.ToString(CultureInfo.InvariantCulture);

    private static string Esc(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static Dictionary<string, JsonElement> Parse(string body)
    {
        var d = new Dictionary<string, JsonElement>();
        if (string.IsNullOrWhiteSpace(body)) return d;
        try
        {
            using var doc = JsonDocument.Parse(body);
            foreach (var p in doc.RootElement.EnumerateObject()) d[p.Name] = p.Value.Clone();
        }
        catch { }
        return d;
    }

    private static double? Num(Dictionary<string, JsonElement> d, string k)
        => d.TryGetValue(k, out var v) && v.TryGetDouble(out var n) ? n : null;



    public void Dispose()
    {
        _cts?.Cancel();
        try { _listener?.Stop(); } catch { }
        try { _listener?.Close(); } catch { }
    }
}
