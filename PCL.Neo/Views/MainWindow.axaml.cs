using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;
using CommunityToolkit.Mvvm.DependencyInjection;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using PCL.Neo.Animations.Easings;
using PCL.Neo.Controls;
using PCL.Neo.Helpers;
using PCL.Neo.Messages;
using PCL.Neo.Services;
using PCL.Neo.ViewModels;
using System;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Threading.Tasks;
using CubicEaseOut = Avalonia.Animation.Easings.CubicEaseOut;

namespace PCL.Neo.Views;

public partial class MainWindow : Window
{
    /// <summary>页面切换动画时长（PCL 的切换是短促淡入，不宜过长）。</summary>
    private static readonly TimeSpan NavAnimationDuration = TimeSpan.FromMilliseconds(240);

    /// <summary>
    /// 页面切换过渡：只用纯淡入淡出（Avalonia 12 原生 API）。
    /// <para>
    /// 不能用 PageSlide.Horizontal：左导航容器和右内容容器是两个独立的 TransitioningContentControl，
    /// 宽度不同（左 180/300，右为剩余宽度），各自按自身宽度做水平滑动时步调不一致——
    /// 中间帧左导航被裁掉一半、新导航跑到窗口中间、右侧两页内容同时显示，画面像被撕裂（实机录屏佐证）。
    /// PCL 本身的切换就是短促淡入，纯 CrossFade 既贴合原版又不会错位。
    /// </para>
    /// </summary>
    /// <summary>
    /// 页面切换：纯淡入淡出（避免双容器 PageSlide 撕裂），曲线复刻 PCL-CE 的 FluentEaseOut，
    /// 淡入淡出都用幂次缓出，观感与 PCL 的短促切换一致。
    /// </summary>
    private static readonly IPageTransition PageTransition = new CrossFade(NavAnimationDuration)
    {
        FadeInEasing = new FluentEaseOut(EasePower.Middle),
        FadeOutEasing = new FluentEaseOut(EasePower.Weak)
    };



    public MainWindow()
    {
        InitializeComponent();

        NavBackgroundBorder.PointerPressed += (i, e) =>
        {
            if (e.GetCurrentPoint(i as Control).Properties.IsLeftButtonPressed)
            {
                BeginMoveDrag(e);
            }
        };
        if (OperatingSystem.IsMacOS())
        {
            // 交通灯交回 AppKit 原生实现（2026-12-14 用户明确要求）。
            // 自绘 Border 圆点有三个历史坑：① 启动遮罩 PanMsg(ZIndex 10) 覆盖全窗口时圆点
            // (ZIndex 5) 被挡住、点了没反应，正是用户说的「启动游戏后小红点不理我」；
            // ② macOS 全屏过渡吞 mouse-up 导致指针捕获残留（见知识库 2026-11-14）；
            // ③ 原生全屏 / 最小化语义要自己逐个对齐。系统交通灯由 AppKit 画在窗口层，
            // Avalonia 的任何 ZIndex 遮罩都盖不住，也不会丢指针事件。
            // 做法：Full decorations + 内容延伸进 48px 标题栏 + PreferSystemChrome，
            // 蓝色顶栏贴到窗口顶、logo 左侧让出交通灯的位置（旧笔记 2026-11-11 的做法）。
            // Avalonia 12 移除了 11 时代的 ExtendClientAreaChromeHints 枚举：
            // Full decorations + ExtendClientAreaToDecorationsHint 即默认保留 AppKit 系统交通灯，
            // 内容延伸进 48px 标题栏区域，蓝色顶栏贴窗口顶、logo 左侧让出交通灯位置。
            SystemDecorations = Avalonia.Controls.WindowDecorations.Full;
            WindowDecorations = Avalonia.Controls.WindowDecorations.Full;
            ExtendClientAreaToDecorationsHint = true;
            ExtendClientAreaTitleBarHeightHint = 48;
            MainBorder.Margin = new Thickness(0, 0, 0, 18);
            TitleLogoPanel.Margin = new Thickness(104, 0, 0, 0);
            BtnTitleClose.IsVisible = false;
            BtnTitleMin.IsVisible = false;

            // 原生交通灯自带拖动 / 缩放 / 全屏语义；整块自绘拖拽网格必须隐藏。
            // 它不仅在延伸标题栏区域抢窗口手势，四角 14×14 的 TopLeft 还正好压在
            // 系统红黄绿圆点上（ZIndex 20 > 顶栏），会让交通灯点不动——这正是
            // 「启动游戏后小红点不理我」的第二个元凶。窗口缩放交回 AppKit。
            GridResize.IsVisible = false;

            // 屏幕顶部系统菜单栏（仅 macOS）：应用菜单 / 文件 / 编辑 / 窗口 / 帮助。
            // 注意：构造期 DataContext 尚未赋值，且 ViewModel 的 Close/Minimize 因 _window 为空无效，
            // 因此菜单项一律用代码后置 Click 处理，不绑 VM 命令。
            SetupNativeMenu();
        }
        else
        {
            WindowButtonsPanel.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right;
            WindowButtonsPanel.Margin = new Thickness(0, 0, 12, 0);
            SetupResizeSides();
        }

        new ThemeHelper(this).Refresh(Application.Current!.ActualThemeVariant);

        BtnTitleClose.Click += async (_, _) =>
        {
            AnimationOut();
            await Task.Delay(180);
            Close();
        };

        BtnTitleMin.Click += (_, _) => WindowState = WindowState.Minimized;

        LeftNavigationControl.Loaded += (_, _) =>
        {
            // 侧栏背景的宽度交给网格第 0 列的 Auto 决定（跟当前页导航内容等宽），
            // 不能再拿 LeftNavigationControl.Bounds.Width 反写 Border.Width —— 那是循环依赖，
            // 只要某次布局把列撑宽（例如 Home 页侧栏是 300），宽度就再也降不回来，
            // 结果 Download/设置 页的 180 宽导航被居中，右边留一片空白。

            // 页面切换过渡（关闭动画时由 OnNavigated 动态禁用）
            LeftNavigationControl.PageTransition = PageTransition;
            RightNavigationControl.PageTransition = PageTransition;
        };

        GridRoot.Opacity = 0; // 在此处初始化透明度，不然将闪现
        Loaded += (_, _) =>
        {
            // 订阅导航事件
            WeakReferenceMessenger.Default.Register<NavigationMessage, Guid>(
                this, NavigationMessage.Channels.Navigated,
                (_, m) => OnNavigated(m));

            AnimationIn();

            if (OperatingSystem.IsMacOS())
            {
                // 系统交通灯默认中心距顶 14px，蓝条中心 24px —— 偏上 10px。
                // 等窗口 frame 稳定后把灯挪到蓝条正中；窗口尺寸变化 / 全屏切换后
                // AppKit 会重置灯位，故 SizeChanged 再补一次。
                void CenterLights() =>
                    Avalonia.Threading.Dispatcher.UIThread.Post(
                        () => MacTrafficLightHelper.CenterVertically(this, 24));
                CenterLights();
                SizeChanged += (_, _) => CenterLights();
            }
        };
        KeyDown += OnWindowKeyDown;
        WeakReferenceMessenger.Default.Register<LaunchOverlayMessage>(this,
            static (r, m) => ((MainWindow)r).ApplyLaunchOverlay(m));

        // 通知与弹窗系统：把呈现层交给主体服务（PCL 风格左下角横幅 + 模态卡片）
        Loaded += (_, _) =>
        {
            Ioc.Default.GetService<NotifyService>()?.Attach(NotifyLayer);
            Ioc.Default.GetService<O4DialogService>()?.Attach(DialogLayer);
        };

        // 取消订阅导航事件
        Unloaded += (_, _) =>
        {
            WeakReferenceMessenger.Default.Unregister<NavigationMessage>(this);
            WeakReferenceMessenger.Default.Unregister<LaunchOverlayMessage>(this);
        };
    }

    private void ApplyLaunchOverlay(LaunchOverlayMessage m)
    {
        if (m.Kind == LaunchOverlayKind.Error)
        {
            HideLaunchOverlay();
            // 用 PCL 风格模态弹窗展示崩溃分析结果，替代原来那个简陋的启动遮罩弹窗
            var text = string.IsNullOrWhiteSpace(m.CrashAnalysis)
                ? "游戏异常退出，未能分析出具体原因。可查看运行日志定位问题。"
                : m.CrashAnalysis;
            Ioc.Default.GetService<NotifyService>()?.Error("游戏异常退出，已生成分析结果");
            _ = ShowCrashDialogAsync(text);
            return;
        }
        if (m.Kind == LaunchOverlayKind.Hidden)
        {
            HideLaunchOverlay();
            return;
        }

        PanMsg.IsVisible = true;
        LaunchOverlayLoading.State = MyLoading.LoadingState.Loading;
        LaunchOverlayLoading.TextLoading = string.IsNullOrWhiteSpace(m.Text) ? "正在启动游戏…" : m.Text;
    }

    private void HideLaunchOverlay() => PanMsg.IsVisible = false;

    /// <summary>崩溃分析结果用统一弹窗系统呈现（PCL 风格卡片）。</summary>
    private static async Task ShowCrashDialogAsync(string text)
    {
        var dialogs = Ioc.Default.GetService<O4DialogService>();
        if (dialogs is null) { OpenLaunchLogFile(); return; }
        var choice = await dialogs.ShowAsync(new DialogRequest(
            "Minecraft 出现错误", text, ["查看日志", "关闭"], IsWarn: true));
        if (choice == "查看日志") OpenLaunchLogFile();
    }

    private static void OpenLaunchLogFile()
    {
        try
        {
            var path = LogService.LogFile;
            ProcessStartInfo psi;
            if (OperatingSystem.IsMacOS())
            {
                psi = new ProcessStartInfo("open") { UseShellExecute = false };
                psi.ArgumentList.Add("-t");
                psi.ArgumentList.Add(path);
            }
            else if (OperatingSystem.IsLinux())
            {
                psi = new ProcessStartInfo("xdg-open") { UseShellExecute = false };
                psi.ArgumentList.Add(path);
            }
            else
            {
                psi = new ProcessStartInfo { FileName = path, UseShellExecute = true };
            }
            Process.Start(psi);
        }
        catch { }
    }

    /// <summary>
    /// macOS 屏幕顶部系统菜单栏。仅 macOS 调用（Windows / Linux 走原来自绘按钮，不建系统菜单栏）。
    /// 结构：应用菜单（偏好设置 ⌘,、退出 ⌘Q，**不含「关于」**）、
    /// 文件（关闭窗口 ⌘W）、编辑（撤销/重做/剪切/拷贝/粘贴/全选，转发到当前焦点控件）、
    /// 窗口（最小化 ⌘M、缩放）、帮助（打开日志 / 功能说明 / 开源协议）。
    /// 说明：Avalonia 11.3 的「窗口级」NativeMenu 不会自动补系统项（隐藏/退出等由系统补的逻辑只在
    /// 应用级菜单路径触发），所以这里全部显式构建；「隐藏其他 / 显示全部」需要原生 IApplicationCommands，
    /// 跨程序集拿不到，故省略，避免做成点了没反应的死项。
    /// </summary>
    private void SetupNativeMenu()
    {
        var mainMenu = new NativeMenu();

        // —— 应用菜单：NativeMenu 第一个子项在 macOS 上即应用菜单，标题自动替换为应用名 ——
        var appMenu = new NativeMenuItem();
        appMenu.Menu = new NativeMenu();

        var prefsItem = new NativeMenuItem("偏好设置…")
        {
            Gesture = new KeyGesture(Key.OemComma, KeyModifiers.Meta)
        };
        prefsItem.Click += (_, _) =>
        {
            if (DataContext is MainWindowViewModel vm) _ = vm.Navigate(4);
        };
        appMenu.Menu.Add(prefsItem);
        appMenu.Menu.Add(new NativeMenuItemSeparator());

        var quitItem = new NativeMenuItem("退出 O4")
        {
            Gesture = new KeyGesture(Key.Q, KeyModifiers.Meta)
        };
        quitItem.Click += (_, _) => CloseWindowAnimated();
        appMenu.Menu.Add(quitItem);
        mainMenu.Add(appMenu);

        // —— 文件 ——
        var fileMenu = new NativeMenuItem("文件");
        fileMenu.Menu = new NativeMenu();
        var closeItem = new NativeMenuItem("关闭窗口")
        {
            Gesture = new KeyGesture(Key.W, KeyModifiers.Meta)
        };
        closeItem.Click += (_, _) => CloseWindowAnimated();
        fileMenu.Menu.Add(closeItem);
        mainMenu.Add(fileMenu);

        // —— 编辑：每一项把对应系统编辑命令转发到当前焦点控件（文本框等会真的执行）——
        var editMenu = new NativeMenuItem("编辑");
        editMenu.Menu = new NativeMenu();
        editMenu.Menu.Add(MakeEditItem("撤销", Key.Z, tb => tb.Undo()));
        editMenu.Menu.Add(MakeEditItem("重做", Key.Z, tb => tb.Redo(), KeyModifiers.Meta | KeyModifiers.Shift));
        editMenu.Menu.Add(new NativeMenuItemSeparator());
        editMenu.Menu.Add(MakeEditItem("剪切", Key.X, tb => tb.Cut()));
        editMenu.Menu.Add(MakeEditItem("拷贝", Key.C, tb => tb.Copy()));
        editMenu.Menu.Add(MakeEditItem("粘贴", Key.V, tb => tb.Paste()));
        editMenu.Menu.Add(new NativeMenuItemSeparator());
        editMenu.Menu.Add(MakeEditItem("全选", Key.A, tb => tb.SelectAll()));
        mainMenu.Add(editMenu);

        // —— 窗口 ——
        var windowMenu = new NativeMenuItem("窗口");
        windowMenu.Menu = new NativeMenu();
        var minItem = new NativeMenuItem("最小化")
        {
            Gesture = new KeyGesture(Key.M, KeyModifiers.Meta)
        };
        minItem.Click += (_, _) => WindowState = WindowState.Minimized;
        windowMenu.Menu.Add(minItem);
        var zoomItem = new NativeMenuItem("缩放");
        zoomItem.Click += (_, _) => ToggleFullScreen();
        windowMenu.Menu.Add(zoomItem);
        mainMenu.Add(windowMenu);

        // —— 帮助 ——
        var helpMenu = new NativeMenuItem("帮助");
        helpMenu.Menu = new NativeMenu();
        var logItem = new NativeMenuItem("打开日志");
        logItem.Click += (_, _) => OpenLaunchLogFile();
        helpMenu.Menu.Add(logItem);
        var featuresItem = new NativeMenuItem("功能说明");
        featuresItem.Click += (_, _) => OpenBundledDoc("FEATURES.md");
        helpMenu.Menu.Add(featuresItem);
        var licenseItem = new NativeMenuItem("开源协议");
        licenseItem.Click += (_, _) => OpenBundledDoc("LICENSE");
        helpMenu.Menu.Add(licenseItem);
        mainMenu.Add(helpMenu);

        NativeMenu.SetMenu(this, mainMenu);
    }

    /// <summary>系统菜单「窗口→缩放」的切换入口（交通灯已交回 AppKit，不再走自绘圆点）。</summary>
    private void ToggleFullScreen()
    {
        // FullScreen 是 macOS 高版本原生全屏（独立 Space、隐藏菜单栏 / Dock），
        // Maximized 只是把窗口撑大，属于老版本全屏。
        WindowState = WindowState == WindowState.FullScreen
            ? WindowState.Normal
            : WindowState.FullScreen;
    }

    /// <summary>播放退出动画后关闭主窗口（主窗口关闭会触发应用退出与清理）。</summary>
    private async void CloseWindowAnimated()
    {
        AnimationOut();
        await Task.Delay(180);
        Close();
    }

    /// <summary>
    /// 构造一个编辑菜单项：点击时把操作转发给当前焦点文本框（Avalonia 11.3 没有公开的
    /// ApplicationCommands / RoutedCommand，编辑命令只能直接调 TextBox 的公开方法）。
    /// 若焦点不在文本框上则静默无操作。
    /// </summary>
    private NativeMenuItem MakeEditItem(string header, Key key, Action<TextBox> action,
        KeyModifiers modifiers = KeyModifiers.Meta)
    {
        var item = new NativeMenuItem(header) { Gesture = new KeyGesture(key, modifiers) };
        item.Click += (_, _) =>
        {
            if (FocusManager?.GetFocusedElement() is TextBox tb)
                action(tb);
        };
        return item;
    }

    /// <summary>
    /// 打开随包分发的文档：优先 .app 内的 Contents/Resources，开发期回退到项目 docs/。
    /// </summary>
    private static void OpenBundledDoc(string fileName)
    {
        try
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            string? found = null;
            while (dir != null)
            {
                var inResources = Path.Combine(dir.FullName, "Resources", fileName);
                if (File.Exists(inResources))
                {
                    found = inResources;
                    break;
                }

                var inDocs = Path.Combine(dir.FullName, "docs", fileName);
                if (File.Exists(inDocs))
                {
                    found = inDocs;
                    break;
                }

                dir = dir.Parent;
            }

            if (found == null) return;

            Process.Start(new ProcessStartInfo { FileName = found, UseShellExecute = true });
        }
        catch { }
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        if (PanMsg.IsVisible)
        {
            HideLaunchOverlay();
            e.Handled = true;
            return;
        }
        if (e.Source is TextBox) return;
        if (DataContext is MainWindowViewModel vm)
        {
            vm.BackCommand.Execute(null);
            e.Handled = true;
        }
    }

    /// <summary>设置页可以关掉动画（低配机器）。</summary>
    private static bool IsAnimationEnabled
    {
        get
        {
            try
            {
                return Ioc.Default.GetService<LauncherSettings>()?.EnableAnimation ?? true;
            }
            catch
            {
                return true;
            }
        }
    }

    private void OnNavigated(NavigationMessage e)
    {
        if (!e.IsMainViewModelChanged) return;

        var forward = e.NavigationType == PCL.Neo.Services.NavigationType.Forward;

        // 页面过渡：关闭动画时撤掉过渡，开启时恢复并按前进/后退设方向
        LeftNavigationControl.PageTransition = IsAnimationEnabled ? PageTransition : null;
        RightNavigationControl.PageTransition = IsAnimationEnabled ? PageTransition : null;
        LeftNavigationControl.IsTransitionReversed = !forward;
        RightNavigationControl.IsTransitionReversed = !forward;

        // 左栏宽度按页面自适应（具体宽度由页面服务 PageService 统一给出）。
        // DoubleTransition 让宽度弹性过渡（不瞬间跳变），无需锁死 300 留白。
        LeftColumnHost.Width = PageService.LeftWidthFor(e.NewMainViewModel);

        // 果冻交错入场：等新页面视觉树挂好、布局稳定后再播（Loaded 而非 Render，
        // 避免在左栏宽度过渡的中间帧取到还在变化的右栏几何）。
        // 右栏只播 Opacity：左栏宽度 0.42s 果冻过渡期间右栏宽度持续变化，
        // 此时叠 Offset 动画会偶发出现「下载页整体左移一点被遮挡」，
        // 这是时序竞态（有时出现有时不出现）的根因。
        if (IsAnimationEnabled)
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                JellyEntrance.Play(LeftNavigationControl);
                JellyEntrance.Play(RightNavigationControl, allowOffset: false);
            }, Avalonia.Threading.DispatcherPriority.Loaded);
        }
    }

    /// <summary>
    /// 顶栏 5 个导航按钮的点击：直接取 Tag 调 ViewModel，避免 CommandParameter 的字符串→int 转换问题。
    /// </summary>
    private void OnNavClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        if (sender is not Control control) return;

        var tag = control.Tag switch
        {
            int i => i,
            string s when int.TryParse(s, out var v) => v,
            _ => 0
        };

        if (tag is >= 1 and <= 5) _ = vm.Navigate(tag);
    }

    /// <summary>八个方向的拖拽缩放条，三平台统一绑定（macOS 无边框模式尤其需要）。</summary>
    private void SetupResizeSides()
    {
        SetupSide("Left", StandardCursorType.LeftSide, WindowEdge.West);
        SetupSide("Right", StandardCursorType.RightSide, WindowEdge.East);
        SetupSide("Top", StandardCursorType.TopSide, WindowEdge.North);
        SetupSide("Bottom", StandardCursorType.BottomSide, WindowEdge.South);
        SetupSide("TopLeft", StandardCursorType.TopLeftCorner, WindowEdge.NorthWest);
        SetupSide("TopRight", StandardCursorType.TopRightCorner, WindowEdge.NorthEast);
        SetupSide("BottomLeft", StandardCursorType.BottomLeftCorner, WindowEdge.SouthWest);
        SetupSide("BottomRight", StandardCursorType.BottomRightCorner, WindowEdge.SouthEast);
    }

    private void SetupSide(string name, StandardCursorType cursor, WindowEdge edge)
    {
        var ctl = this.Get<Control>(name);
        ctl.Cursor = new Cursor(cursor);
        ctl.PointerPressed += (i, e) =>
        {
            if (e.GetCurrentPoint(i as Control).Properties.IsLeftButtonPressed)
            {
                BeginResizeDrag(edge, e);
            }
        };
    }

    /// <summary>
    /// 进入窗口的动画。
    /// </summary>
    private async void AnimationIn()
    {
        if (!IsAnimationEnabled)
        {
            GridRoot.Opacity = 1;
            return;
        }

        // AnimationHelper 性能太差，换用 CompositionAnimation
        await Task.Delay(100);

        var mainWindowCompositionVisual = ElementComposition.GetElementVisual(GridRoot)!;
        var compositor = mainWindowCompositionVisual.Compositor;

        var opacityFrameAnimation = compositor.CreateScalarKeyFrameAnimation();
        opacityFrameAnimation.Duration = TimeSpan.FromMilliseconds(250);
        opacityFrameAnimation.InsertKeyFrame(0f, 0f, new CubicEaseOut());
        opacityFrameAnimation.InsertKeyFrame(1f, 1f, new CubicEaseOut());
        opacityFrameAnimation.Target = "Opacity";

        var rotateTransformAngleAnimation = compositor.CreateScalarKeyFrameAnimation();
        rotateTransformAngleAnimation.Duration = TimeSpan.FromMilliseconds(500);
        rotateTransformAngleAnimation.InsertKeyFrame(0f, -0.06f, new MyBackEaseOut(EasePower.Weak));
        rotateTransformAngleAnimation.InsertKeyFrame(1f, 0f, new MyBackEaseOut(EasePower.Weak));
        rotateTransformAngleAnimation.Target = "RotationAngle";

        var translateTransformYAnimation = compositor.CreateVector3KeyFrameAnimation();
        translateTransformYAnimation.Duration = TimeSpan.FromMilliseconds(600);
        translateTransformYAnimation.InsertKeyFrame(0f, new Vector3(0f, 60f, 0f), new MyBackEaseOut(EasePower.Weak));
        translateTransformYAnimation.InsertKeyFrame(1f, new Vector3(0f, 0f, 0f), new MyBackEaseOut(EasePower.Weak));
        translateTransformYAnimation.Target = "Offset";

        var animationGroup = compositor.CreateAnimationGroup();
        animationGroup.Add(opacityFrameAnimation);
        animationGroup.Add(rotateTransformAngleAnimation);
        animationGroup.Add(translateTransformYAnimation);

        var size = mainWindowCompositionVisual.Size;
        mainWindowCompositionVisual.CenterPoint = new Vector3D((float)size.X / 2, (float)size.Y / 2,
            (float)mainWindowCompositionVisual.CenterPoint.Z);

        mainWindowCompositionVisual.StartAnimationGroup(animationGroup);
    }

    /// <summary>
    /// 关闭窗口的动画。
    /// </summary>
    private void AnimationOut()
    {
        // AnimationHelper 性能太差，换用 CompositionAnimation

        var mainWindowCompositionVisual = ElementComposition.GetElementVisual(GridRoot)!;
        var compositor = mainWindowCompositionVisual.Compositor;

        var opacityFrameAnimation = compositor.CreateScalarKeyFrameAnimation();
        opacityFrameAnimation.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        opacityFrameAnimation.DelayTime = TimeSpan.FromMilliseconds(40);
        opacityFrameAnimation.Duration = TimeSpan.FromMilliseconds(140);
        opacityFrameAnimation.InsertKeyFrame(0f, 1f, new QuadraticEaseOut());
        opacityFrameAnimation.InsertKeyFrame(1f, 0f, new QuadraticEaseOut());
        opacityFrameAnimation.Target = "Opacity";

        var rotateTransformAngleAnimation = compositor.CreateScalarKeyFrameAnimation();
        rotateTransformAngleAnimation.Duration = TimeSpan.FromMilliseconds(180);
        rotateTransformAngleAnimation.InsertKeyFrame(0f, 0f, new QuadraticEaseOut());
        rotateTransformAngleAnimation.InsertKeyFrame(1f, 0.0006f, new QuadraticEaseOut());
        rotateTransformAngleAnimation.Target = "RotationAngle";

        var translateTransformYAnimation = compositor.CreateVector3KeyFrameAnimation();
        translateTransformYAnimation.Duration = TimeSpan.FromMilliseconds(180);
        translateTransformYAnimation.InsertKeyFrame(0f, new Vector3(0f, 0f, 0f), new QuadraticEaseOut());
        translateTransformYAnimation.InsertKeyFrame(1f, new Vector3(0f, 20f, 0f), new QuadraticEaseOut());
        translateTransformYAnimation.Target = "Offset";

        var scaleTransformAnimation = compositor.CreateVector3KeyFrameAnimation();
        scaleTransformAnimation.Duration = TimeSpan.FromMilliseconds(180);
        scaleTransformAnimation.InsertKeyFrame(0f, new Vector3(1f, 1f, 1f), new QuadraticEaseOut());
        scaleTransformAnimation.InsertKeyFrame(1f, new Vector3(0.88f, 0.88f, 1f), new QuadraticEaseOut());
        scaleTransformAnimation.Target = "Scale";

        var animationGroup = compositor.CreateAnimationGroup();
        animationGroup.Add(opacityFrameAnimation);
        animationGroup.Add(rotateTransformAngleAnimation);
        animationGroup.Add(translateTransformYAnimation);
        animationGroup.Add(scaleTransformAnimation);

        var size = mainWindowCompositionVisual.Size;
        mainWindowCompositionVisual.CenterPoint = new Vector3D((float)size.X / 2, (float)size.Y / 2,
            (float)mainWindowCompositionVisual.CenterPoint.Z);

        mainWindowCompositionVisual.StartAnimationGroup(animationGroup);
    }
}
