using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Data.Core.Plugins;
using Avalonia.Markup.Xaml;
using CommunityToolkit.Mvvm.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using PCL.Neo.Core.Models.Minecraft.Java;
using PCL.Neo.Core.Service.Accounts;
using PCL.Neo.Core.Service.Accounts.MicrosoftAuth;
using PCL.Neo.Core.Service.Game;
using PCL.Neo.Services;
using PCL.Neo.ViewModels;
using PCL.Neo.ViewModels.Download;
using PCL.Neo.ViewModels.Home;
using PCL.Neo.ViewModels.Online;
using PCL.Neo.ViewModels.Other;
using PCL.Neo.ViewModels.Setup;
using PCL.Neo.Views;
using PCL.Neo.Views.Online;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace PCL.Neo;

public class App : Application
{
    private WindowDebugBridge? _windowDebug;

    // public static Java? JavaManager { get; private set; }
    // public static IStorageProvider StorageProvider { get; private set; } = null!;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    private static IServiceProvider ConfigureServices()
    {
        return new ServiceCollection()
            .AddTransient<MainWindowViewModel>()
            .AddTransient<HomeViewModel>().AddTransient<HomeSubViewModel>()
            .AddTransient<OnlineViewModel>().AddTransient<OnlineSubViewModel>()
            .AddTransient<DownloadViewModel>().AddTransient<DownloadSubViewModel>()
            .AddTransient<SetupViewModel>().AddTransient<SetupSubViewModel>()
            .AddTransient<OtherViewModel>().AddTransient<OtherSubViewModel>()
            .AddSingleton<DownloadSession>()
            .AddSingleton<SetupSession>()
            .AddSingleton<OtherSession>()
            .AddSingleton<DownloadManager>()
            .AddSingleton<LauncherSettings>()
            .AddSingleton<LogService>()
            .AddSingleton<TaowaService>()
            .AddSingleton<DebugBridgeService>()

            .AddSingleton<INavigationService, NavigationService>()
            .AddSingleton<StorageService>()
            .AddSingleton<UserService>()
            .AddSingleton<JobService>()
            .AddSingleton<IAccountService, AccountService>()
            .AddSingleton<MicrosoftLoginService>()
            .AddSingleton<IJavaManager, JavaManager>()
            .AddSingleton<IGameService, GameService>()
            .AddSingleton<IGameLauncherService, GameLauncherService>()
            .AddSingleton<IMicrosoftAuthService, MicrosoftAuthService>()
            .BuildServiceProvider();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Ioc.Default.ConfigureServices(ConfigureServices());

        // 9(a)：进程内 C ABI 能力协商（op=version，不联网）。库缺失 / 架构不符时
        // 只记一条日志，不影响 pclcli 子进程这条主路径。
        var abi = PclNativeBridge.Probe();
        Ioc.Default.GetService<LogService>()?.Info($"[C ABI] {abi.Message}");
        if (abi.Available)
            Ioc.Default.GetService<LogService>()?.Info($"[C ABI] 能力：{abi.Capabilities}");

        var vm = Ioc.Default.GetRequiredService<MainWindowViewModel>();
        Task.Run(Ioc.Default.GetRequiredService<IJavaManager>().JavaListInitAsync);
        Task.Run(Ioc.Default.GetRequiredService<DebugBridgeService>().Start);
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Avoid duplicate validations from both Avalonia and the CommunityToolkit.
            // More info: https://docs.avaloniaui.net/docs/guides/development-guides/data-validation#manage-validationplugins
            var window = new MainWindow { DataContext = vm };
            desktop.MainWindow = window;

            // 窗口调试桥：C# 主进程内提供 /state /resize /drag 探针（仅本机 7323）
            _windowDebug = new WindowDebugBridge(() => desktop.MainWindow, msg => Console.WriteLine(msg));
            _windowDebug.Start();

            // 9(b)：真正退出时清掉除游戏外的全部后台活动。
            // 后台启动只是 window.Hide()，不触发 Closing；游戏退出后的 RestoreMainWindow
            // 只是 Show()，同样不触发 —— 所以这里不会误清。
            window.Closing += (_, _) => ShutdownCleanup.RunOnce();
            desktop.ShutdownRequested += (_, _) => ShutdownCleanup.RunOnce();
            desktop.Exit += (_, _) => ShutdownCleanup.RunOnce();
            AppDomain.CurrentDomain.ProcessExit += (_, _) => ShutdownCleanup.RunOnce();

            // 由于导航改成了异步方法，在构造函数中无法正常导向首页，需要在此处导向
            Ioc.Default.GetRequiredService<INavigationService>().GoToAsync<HomeViewModel>()
                .Wait(); // TODO: idk if this is appropriate
        }

        // 让 SukiUI 使用 O4 的强调蓝（官方 API：自定义 SukiColorTheme）
        try
        {
            var o4Blue = new SukiUI.Models.SukiColorTheme(
                "O4 Blue",
                Avalonia.Media.Color.FromRgb(0x13, 0x70, 0xF3),
                Avalonia.Media.Color.FromRgb(0x48, 0x90, 0xF5));
            var sukiTheme = Avalonia.Application.Current?.Styles.OfType<SukiUI.SukiTheme>().FirstOrDefault();
            sukiTheme?.ChangeColorTheme(o4Blue);
        }
        catch (System.Exception ex) { System.Console.WriteLine("[Theme] 应用 O4 主题色失败：" + ex.Message); }
        base.OnFrameworkInitializationCompleted();
    }

}
