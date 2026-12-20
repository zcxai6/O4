using System;
using Microsoft.Extensions.DependencyInjection;
using PCL.Neo.Core.Service.Accounts;
using PCL.Neo.Core.Service.Accounts.MicrosoftAuth;
using PCL.Neo.Core.Service.Game;
using PCL.Neo.Core.Models.Minecraft.Java;
using PCL.Neo.ViewModels;
using PCL.Neo.ViewModels.Download;
using PCL.Neo.ViewModels.Home;
using PCL.Neo.ViewModels.Online;
using PCL.Neo.ViewModels.Other;
using PCL.Neo.ViewModels.Setup;

namespace PCL.Neo.Services;

/// <summary>
/// 主体服务：集中管理依赖注入的注册，按「页面 / 主体状态 / 功能小服务」分组。
/// 从 App.axaml.cs 抽出来，避免注册表和启动流程融在一团；新增服务只需在对应分组加一行。
/// </summary>
public static class ServiceRegistry
{
    public static IServiceProvider Build() => Configure(new ServiceCollection());

    private static IServiceProvider Configure(IServiceCollection s)
    {
        RegisterPages(s);
        RegisterCoreState(s);
        RegisterFeatureServices(s);
        return s.BuildServiceProvider();
    }

    /// <summary>页面层：主/子 ViewModel 与页面导航服务。</summary>
    private static void RegisterPages(IServiceCollection s)
    {
        s.AddTransient<MainWindowViewModel>();
        s.AddTransient<HomeViewModel>().AddTransient<HomeSubViewModel>();
        s.AddTransient<OnlineViewModel>().AddTransient<OnlineSubViewModel>();
        s.AddTransient<DownloadViewModel>().AddTransient<DownloadSubViewModel>();
        s.AddTransient<SetupViewModel>().AddTransient<SetupSubViewModel>();
        s.AddTransient<OtherViewModel>().AddTransient<OtherSubViewModel>();

        s.AddSingleton<INavigationService, NavigationService>();
        s.AddSingleton<PageService>();
    }

    /// <summary>主体状态：跨页面共享的会话、配置、日志、队列。</summary>
    private static void RegisterCoreState(IServiceCollection s)
    {
        s.AddSingleton<DownloadSession>();
        s.AddSingleton<SetupSession>();
        s.AddSingleton<OtherSession>();
        s.AddSingleton<LauncherSettings>();
        s.AddSingleton<LogService>();
        s.AddSingleton<DownloadManager>();
        s.AddSingleton<NotifyService>();
        s.AddSingleton<O4DialogService>();
    }

    /// <summary>功能小服务：一类职责一个服务，彼此独立，便于单独替换/测试。</summary>
    private static void RegisterFeatureServices(IServiceCollection s)
    {
        s.AddSingleton<StorageService>();
        s.AddSingleton<UserService>();
        s.AddSingleton<JobService>();

        // 账号 / Java / 游戏启动
        s.AddSingleton<IAccountService, AccountService>();
        s.AddSingleton<IMicrosoftAuthService, MicrosoftAuthService>();
        s.AddSingleton<MicrosoftLoginService>();
        s.AddSingleton<IJavaManager, JavaManager>();
        s.AddSingleton<IGameService, GameService>();
        s.AddSingleton<IGameLauncherService, GameLauncherService>();

        // 联机 / 调试桥
        s.AddSingleton<TaowaService>();
        s.AddSingleton<DebugBridgeService>();
    }
}
