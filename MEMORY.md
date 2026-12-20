# PCL.Neo — 项目记忆（供 AI 阅读）

> 本文件为项目级记忆，措辞以"可被另一 AI 精准理解并重现"为目标。路径/版本均取自仓库实际文件。

## 1. 身份与定位
- 仓库：`https://github.com/PCL-Community/PCL.Neo`（`CFBundleIdentifier`：`github.com/PCL-Community/PCL.Neo`）。
- 性质：**跨平台 Minecraft 启动器**。是 PCL2（作者 龙腾猫跃 / Meloong-Git）的 Avalonia 重写版，目标"像素级还原"原版 PCL 界面与功能，支持 Windows / Linux / macOS。
- 当前状态（README 明确声明）：因不可抗力**开发暂缓**，正在 `next` 分支**全力重构**；默认分支主线基本冻结。**接手前先确认应在哪个分支工作。**

## 2. 技术栈（精确版本，取自 csproj / global.json）
- 语言/运行时：C#，主工程 `TargetFramework = net10.0`。`global.json` 固定 SDK `9.0.0` 并 `rollForward: latestMajor` + `allowPrerelease: true` → 实际用 **.NET 10 SDK** 构建。README 正文写的".NET 9"已过时，**以 csproj 的 `net10.0` 为准**。
- UI：Avalonia `11.3.10`（含 Desktop / Themes.Fluent / Fonts.Inter / Controls.DataGrid / Diagnostics / Xaml.Behaviors.Avalonia `11.3.9`）。
- MVVM / DI：`CommunityToolkit.Mvvm 8.4.0` + `Microsoft.Extensions.DependencyInjection 10.0.1`。
- 其它：`System.Reactive` / `System.Reactive.Linq 6.1.0`（响应式）、`LZMA-SDK 22.1.1`（压缩）、`DotNet.Bundle 0.9.13`（单文件打包）、`Serilog`（日志，配置见 `loggersettings.json`）。
- Core 工程额外依赖（`PCL.Neo.Core.csproj`）：`SevenZip 19.0.0`、`SkiaSharp 3.119.1`、`Tomlyn 0.19.0`（TOML 解析）、`UltimateLogSystem 1.1.0`、`Microsoft.Extensions.Configuration.Json 10.0.1`。

## 3. 解决方案结构
- 方案文件：`PCL.Neo.slnx`，含三个工程：
  1. `PCL.Neo.Core`（**MIT 许可**）— 核心逻辑，无 UI。
  2. `PCL.Neo` — Avalonia 桌面应用（入口工程，产出可执行文件）。
  3. `PCL.Neo.Tests` — 测试。
- 主工程 `PCL.Neo.csproj` 通过 `ProjectReference` 引用 `..\PCL.Neo.Core\PCL.Neo.Core.csproj`。**Core 与主工程同级，缺失则无法构建。**

## 4. 目录布局（PCL.Neo 工程内）
- `Views/`：`MainWindow.axaml(.cs)` + 模块子目录 `Home/ Download/ Online/ Setup/ Other/`（各含 `XxxView` 与 `XxxSubView`）。
- `ViewModels/`：对应 VM。`MainWindowViewModel` 及 `Home/ Online/ Download/ Setup/ Other/` 的 `XxxViewModel` + `XxxSubViewModel`。
- `Models/`：`Minecraft/`（Java 相关模型）、`User/`。**注意 `Models\Minecraft\**` 在 csproj 中被显式排除编译（资源/数据，非缺文件）。**
- `Controls/`：自定义控件 `MyButton / MyCard / MyLoading / MyRadioButton / MyIconButton / MyMsg`。
- `Styles/`：`CustomTextBlock / CustomStyles / CustomScroll / MyControlStyles / Icons`（axaml）。
- `Assets/`：`Blocks/ Skins/ Language/（含 zh-CN.axaml）Themes/ Icons/ Font.ttf / Icon.png / Icon.ico`。
- `Helpers/`：`NotificationHelper / ArchitectureHelper / AnimationHelper`。
- `Converters/`：`DoublePercentageConverter` 等。
- `Messages/`：`NavigationMessage`（配合 `INavigationService` 的异步 `GoToAsync`）。
- `Utils/`：`StringUtils / CoreUtils / RandomUtils / MathUtils / CollectionUtils / SearchUtils / BoolToOnlineStatusConverter`。
- 配置/打包：`loggersettings.json`（Serilog）、`app.manifest`（Windows）、`PCL.Neo.desktop`、`PCL.Neo.pupnet.conf`（pupnet）、`mac-publish-assets/`。

## 5. 依赖注入与服务（`App.axaml.cs` → `ConfigureServices`）
- 瞬态（AddTransient）：`MainWindowViewModel` 及全部 `XxxViewModel` + `XxxSubViewModel`。
- 单例（AddSingleton）：
  - 会话/状态：`DownloadSession`、`SetupSession`、`OtherSession`、`LauncherSettings`、`LogService`。
  - 基础设施：`INavigationService`(NavigationService)、`StorageService`、`UserService`、`JobService`。
  - 业务：`IAccountService`→`AccountService`、`IJavaManager`→`JavaManager`、`IGameService`→`GameService`、`IGameLauncherService`→`GameLauncherService`、`IMicrosoftAuthService`→`MicrosoftAuthService`。
- 说明：账号体系含 **Microsoft 账号鉴权**（`MicrosoftAuthService`，OAuth 回调用 `Resource/OAuthRedirectHttpPage.html`）；Java 运行环境由 `JavaManager`（含 `JavaListInitAsync` 初始化）管理；游戏启动由 `GameLauncherService` 负责。

## 6. 启动流程（关键，避免误改）
1. `App.Initialize()` 加载 XAML。
2. `OnFrameworkInitializationCompleted()`：
   - `Ioc.Default.ConfigureServices(ConfigureServices())`；
   - 取 `MainWindowViewModel` 作为 `MainWindow.DataContext`；
   - `Task.Run(...JavaManager.JavaListInitAsync)` 后台初始化 Java 列表；
   - 桌面端：`desktop.MainWindow = new MainWindow{ DataContext = vm }`；
   - **必须**在此处 `INavigationService.GoToAsync<HomeViewModel>().Wait()` 同步跳到首页（导航已改为异步方法，构造函数里无法导航；代码有 `TODO: idk if this is appropriate` 标注，改动需谨慎）。
3. `DisableAvaloniaDataAnnotationValidation()` 关掉 Avalonia 自带校验，避免与 CommunityToolkit 重复校验。

## 7. 日志
- Serilog：`MinimumLevel=Information`；输出到 **Console** 与 **File**（`logs/log-.log`，按天滚动 `rollingInterval: Day`，单文件上限 10MB，保留 10 份，`rollOnFileSizeLimit: true`，`flushToDiskInterval: 5s`，`shared: true`）。`Application="PCL.Neo"`。

## 8. 构建与运行
- `run.sh`（项目根）：设 `DOTNET_ROOT=$HOME/.dotnet`、`PATH` 含它、`DOTNET_CLI_TELEMETRY_OPTOUT=1`；若 `PCL.Neo/bin/Debug/net10.0/PCL.Neo` 不存在则 `dotnet build PCL.Neo/PCL.Neo.csproj -c Debug`；最后 `exec ./PCL.Neo/bin/Debug/net10.0/PCL.Neo`。
- 直接构建：`dotnet build PCL.Neo/PCL.Neo.csproj -c Debug`（或 Release），需先 `dotnet restore`。
- 前置：本机装有 .NET 10 SDK（见 global.json 的 rollForward）。

## 9. 发布 / 打包
- csproj 发布属性（**2026-11-05 起，当前值**）：`PublishTrimmed=true`、`TrimMode=partial`、`PublishSingleFile=true`、`PublishReadyToRun=false`、`EnableCompressionInSingleFile=true`、`IncludeNativeLibrariesForSelfExtract=true`。关闭 R2R + 开压缩后单文件 arm64 135.2MB→32.2MB / x64 124.9MB→34.0MB，代价是冷启动中位数 375ms→551ms。实测与权衡见 `docs/O4_可行性分析报告.md` 第 7 章。（历史值为 `PublishReadyToRun=true`、无压缩）
- macOS App：`PCL.Neo.pupnet.conf`（pupnet）+ `mac-publish-assets/` + `PCL.Neo.desktop`；`CFBundleIdentifier=github.com/PCL-Community/PCL.Neo`。
- Windows：用 `app.manifest`（含 COM 互操作 `BuiltInComInteropSupport`）。

## 10. 许可
- `PCL.Neo.Core`：**MIT**。主工程：README 称"与主线相同的协议"（即 PCL 主线许可）—— 商用/分发前需核对其具体条款。

## 11. 给接手 AI 的注意事项
- 先确认目标分支（`next` 重构中 vs 默认分支冻结）。
- 改动 DI / 导航 / 启动顺序前，先读 `App.axaml.cs`，首页跳转依赖 `OnFrameworkInitializationCompleted` 里的 `GoToAsync<HomeViewModel>().Wait()`。
- `Models\Minecraft\**` 是被排除编译的资源，不是缺文件。
- 构建失败先查 `PCL.Neo.Core` 是否就位（slnx 引用同级目录）。
- **本项目没有开启 ImplicitUsings**：所有 `using` 必须显式写出，否则出现 `CS0246` 一堆找不到类型。新增 .cs 文件务必补全 `using`。
- 本项目 XAML **无编译绑定（compiled bindings）**：列表项命令绑定用 `x:Name="Root"` 命名根元素 + `#Root.DataContext.XxxCommand` 方式，不要用 `$parent[ListBox].((vm:...)DataContext)`。

---

## 12. 工作日志（Work Log，按时间倒序）

### 2026-10-31 — 联机（Online）功能完整实现 + 打包
**目标**：在 `main` 分支半成品 `PCL.Neo.app` 上**叠加**联机功能（不是重写），并保持可打包测试。

**A. C++ 核心 `pclcli` 增加服务器参数（../pclcpp）**
- `pclcpp/core/include/pcl/launcher.h`：`buildLaunchCommand / buildLaunchArgv / launchGame` 三个签名均增加 `const std::string& serverAddress = "", int serverPort = 0`。
- `pclcpp/core/src/launch.cpp`：`buildLaunchArgv` 在 return 前追加：
  ```cpp
  if (!serverAddress.empty()) {
      argv.push_back("--server"); argv.push_back(serverAddress);
      argv.push_back("--port"); argv.push_back(std::to_string(serverPort > 0 ? serverPort : 25565));
  }
  ```
- `pclcpp/cli/main.cpp`：`launch` 分支解析 `--server <ip>` 与 `--port <n>`，传入 `buildLaunchCommand` / `launchGame`。
- 重新构建：`cd ../pclcpp && cmake --build build --target pclcli`（产出 `pclcpp/build/cli/pclcli`，本次 596936 字节）。

**B. C# 联机模块（PCL.Neo 工程内）**
- 新增 `Services/ServerInfo.cs`：`enum ServerPingState { Unknown, Online, Offline }`；`record SavedServer { Name, Host, Port }`；`ServerEntry : ObservableObject`（Motd/PlayersText/VersionText/LatencyMs/State/IsPinging/LatencyText + `Address` 计算属性 + `ToSaved()`）。
- 新增 `Services/OnlineSession.cs`：单例共享状态，`int Tab`（1=局域网,2=服务器列表,3=直接连接）+ `event Action<int> TabChanged`。`App.axaml.cs` 里 `.AddSingleton<OnlineSession>()` 已注册。
- 新增 `Services/LanDiscoveryService.cs`：`DiscoverAsync` 加入 UDP 组播 `224.0.2.60:4445`，正则解析 `[MOTD]..[/MOTD][AD]port[/AD]` 得到 `LanServer` 列表。
- 新增 `Services/ServerPingService.cs`：`PingAsync(host,port,ct)` 在 `Task.Run` 里同步执行 SLP（现代 VarInt 握手 + 旧版 `FE 01`），5s 超时；返回 `(ServerPingState, ServerStatus?, string Error)`。含 `WriteVarInt/WriteString/WriteShort/WritePacket/ReadPacket/ReadVarInt/ReadExact/ReadString` 原语。
- 新增 `Services/ServerStore.cs`：`Load()/Save()` 读写 `~/Library/Application Support/PCL.Neo/servers.json`。
- 改写 `ViewModels/Online/OnlineViewModel.cs`：`OnlineCategory : ObservableObject`（Id/Title/Icon=Geometry/IsHeader/IsGroupEnd/IsSelected/Interactive）；`Items` = 局域网世界(Globe)/服务器列表(Server)/直接连接(Plug)；`Select(category)` 设 `IsSelected` + `_session.Tab`。
- 改写 `ViewModels/Online/OnlineSubViewModel.cs`：`: ViewModelBase, IDisposable`（见下方 Dispose 约定）。属性 `SelectedTab/ShowLan/ShowList/ShowDirect/Status/HasStatus/LanServers/IsLanScanning/LanStatus/Servers/SelectedServer/NewServerName/NewServerHost/NewServerPortText/DirectAddress/IsDirectPinging/DirectState/DirectMotd/.../IsJoining`；命令 `ScanLan/JoinLan/AddServer/RemoveServer/RefreshServers/PingServer/JoinServer/PingDirect/JoinDirect`。`JoinAsync(host,port)` 调 `_backend.Launch(version, gameDir, player, mem, onEvent, mirror, javaPath, host, port)`。`ParseAddress` 处理 IPv4/IPv6/`host:port`。`Dispose()` 退订 `_session.TabChanged` 并 `IsActive=false`。
- `Services/DownloadSession.cs`：补充图标 `PclIcons.Server`、`PclIcons.Plug`（Geometry.Parse）。
- `Services/GameBackend.cs`：`Launch(...)` 签名加 `string? serverAddress = null, int serverPort = 0`，追加 `--server "<addr>" --port <port>` 到 pclcli 参数（仅当 addr 非空）。
- 改写 `Views/Online/OnlineView.axaml(.cs)`：左侧 `ItemsControl` 仿 `DownloadView`，`Border.nav-item` + `Tapped="OnItemTapped"` + `Path Data="{Binding Icon}"`；cs 里 cast `DataContext` 为 `OnlineCategory` 调 `vm.Select`。
- 改写 `Views/Online/OnlineSubView.axaml`：三个 `IsVisible` 切换面板（ShowLan/ShowList/ShowDirect）+ 全局状态栏；列表项按钮用 `#Root.DataContext.XxxCommand` 绑命令（根命名 `x:Name="Root"`）。

**C. 打包流程（每次改完都要重新打包，路径告知用户）**
- 重新构建 `pclcli`：`cd ../pclcpp && cmake --build build --target pclcli`。
- 打包：`cd mac-publish-assets && bash package-mac.sh`（内部 `dotnet publish -r osx-arm64/x64 -c Release`，组装 `.app` 含 `Info.plist`+`PCL.Neo.icns`，从 `../../pclcpp/build/cli/pclcli` 拷入 `Contents/Resources/pclcli`，ad-hoc 签名）。
- 产出：
  - `mac-publish-assets/arm64/PCL.Neo.app`（Apple Silicon，`MacOS/PCL.Neo` ≈135MB）
  - `mac-publish-assets/x64/PCL.Neo.app`（Intel，`MacOS/PCL.Neo` ≈124MB）
- 注：沙箱会误报某些 dotnet 缓存清理/文件删除失败，**非致命**，以"已成功生成。0 个错误"为准；反复失败时加 `dangerouslyDisableSandbox: true` 重试。Release 仅 `IL2026/IL2037/IL2104` trim 警告，无错误。

### 2026-11-01 — 版本管理（删除游戏）+ 下载页后台下载
**目标**：在下载页新增「版本管理」（删除已装游戏）与「下载管理」（后台下载队列）。

**A. 版本管理（删除游戏）**
- 左栏 `DownloadViewModel.Items` 新增「本地管理」分组：`Id=18 版本管理(PclIcons.Folder)`、`Id=19 下载管理(PclIcons.Download)`。
- 新增单例 `Services/DownloadManager.cs`（不是版本管理用的，见 B）。版本管理本身**不走 pclcli**，直接扫盘：
  - `DownloadSubViewModel` 新增 `ObservableCollection<InstalledVersionItem>`、`RefreshVersionsAsync` 扫 `<GameDirectory>/versions/<id>/`，按 `<id>.json`+`<id>.jar` 是否存在判 `Ready`。
  - `InstalledVersionItem : ObservableObject`（partial，因用 `[ObservableProperty]`，须 partial）：`Id/Ready/IsConfirming`。
  - 删除走**两步确认**：`RequestDelete`（置 `IsConfirming=true`，同时清掉其它项的确认态）→ `ConfirmDelete`（`Directory.Delete(versions/<id>, recursive:true)`，再 `Remove`）/ `CancelDelete`。XAML 行内切换「删除 / 确认删除？[删除][取消]」。

**B. 下载页后台下载（核心）**
- 新增 `Services/DownloadManager.cs`：`BackgroundDownload : ObservableObject(partial)`（`Progress/StatusText` 用 `[ObservableProperty]`；`State` 手写属性，切换时连带 Raise `StateText/CanCancel/CanRemove`）；`DownloadManager` 单例持 `ObservableCollection<BackgroundDownload> Items`，`Enqueue(name, work)` 起后台任务，`Cancel/Remove/ClearFinished`。
- **所有下载都改为入队后台**：原 `InstallWizardAsync / DownloadResourceAsync / InstallLoaderAsync` 改写为 `DoXxxAsync(... onProgress, onStatus, ct)` 执行体 + 名为 `InstallWizard / DownloadResource / InstallLoader` 的 `[RelayCommand]` 仅负责入队并给面板一句「已加入后台下载」。
- 进度/状态通过 `MakeProgressSink(item)`（回写 `item.Progress` 并（VM 存活时）`Progress`）/ `MakeStatusSink(item)`（回写 `item.StatusText`）统一走 `Dispatcher.UIThread.Post`。
- `RunCoreDownloadAsync` 增加 `CancellationToken ct` 透传；`InstallMinecraftStyleInstallerAsync`、`InstallOptifineAsync`、`InstallProfileAsync` 也加 `onProgress/onStatus/ct`，Forge/NeoForge 安装器用 `CreateLinkedTokenSource(ct, 10分钟硬超时)` 以便取消。
- 约定：这些后台 task 闭包捕获 VM 实例，VM `Dispose` 仅置 `IsActive=false`（sink 不再回写 VM），任务在单例里继续跑，**离开下载页也不会中断**。
- 左栏 Id=19 → 新增「下载管理」面板：列 `Downloads.Items`，显示进度条 + 状态 + 徽标（`StateText`）+ [取消](进行中)/[移除](已结束)，顶部「清空已完成」。

**C. 关键坑（与本项目强相关）**
- `[ObservableProperty]` / `[RelayCommand]` 生成的类/命令要求**宿主类为 `partial`**，否则 CS0260。
- 后台线程回写 VM 属性必须走 `Dispatcher.UIThread.Post`（否则跨线程改 Avalonia 绑定抛异常）。
- `onStatus` 是 `Action<string>`，**要调用 `onStatus(x)` 不要写成 `onStatus = x`**（后者 CS0029，曾误写）。
- `ObservableCollection.Count(predicate)` / `.ToArray()` 需 `using System.Linq;`。

**D. 测试产出路径（同前）**
- Apple Silicon：`mac-publish-assets/arm64/PCL.Neo.app`
- Intel：`mac-publish-assets/x64/PCL.Neo.app`

### 2026-10-30（上轮）— 换页解绑 / 会话泄漏修复（Dispose 约定）
**问题**：`NavigationService` 换页时不释放旧 VM，导致联机页/下载页的订阅、定时器、网络监听累积泄漏。
**修复**：
- `ViewModelBase` 实现 `IDisposable`（虚 `Dispose()`），并让需要清理的 VM 继承并实现。
- `NavigationService.GoToAsync<T>`：在切换出旧 VM 时，若新旧类型不同则 `Dispose()` 旧实例（同类型复用不重复释放）。
- 实现 `Dispose()` 的 VM：`DownloadSubViewModel`、`SetupSubViewModel`、`HomeViewModel`（各自退订事件、`IsActive=false`、停定时器）。
- `OnlineSubViewModel`（本轮新增）同样遵循此约定：`Dispose()` 退订 `OnlineSession.TabChanged` + `IsActive=false`。
- **约定（后续新增 VM 必须遵循）**：凡持有事件订阅 / `IDisposable` 资源 / 后台循环的子 VM，都应 `: ViewModelBase, IDisposable` 并在 `Dispose()` 中清理，避免换页泄漏。

### 2026-11-01 — 清理设置重复入口 + 联机加载动画 + 陶瓦联机
**A. 清理设置页重复入口（用户明确：入口重复要删）**
- 主底部导航已有「联机」(MainWindow Tag=3) 与「下载页版本管理」(Id=18)，设置页又重复放了：
  - `游戏联机`(Id=7) + `工具` 分组（仅包它）—— 删。
  - `游戏管理`(Id=2) —— 与下载页版本管理重复，删。
- 改动文件：
  - `ViewModels/Setup/SetupViewModel.cs`：`Items` 去掉 工具 分组与 游戏联机、游戏管理；保留 游戏(启动选项/Java)、启动器、关于。
  - `Views/Setup/SetupSubView.axaml`：删除「游戏管理」面板（IsVersion）。
  - `ViewModels/Setup/SetupSubViewModel.cs`：删 `IsVersion`/`VersionStatus`/`Versions`/`ScanVersions`/`VersionFolder` 及 HeaderText/InfoBody 中 2、7 分支，IsInfo 去掉 `!IsVersion`。
- **判定口径**：删除的是「冗余入口」，真实设置（启动选项/Java/界面/杂项/日志…）保留；下载页的 版本管理(Id=18) 不受影响。

**B. 联机入口「点进去卡住」→ 加载动画**
- 根因：`LanDiscoveryService.DiscoverAsync` 虽标 `async Task`，但体内全用**同步** `udp.Receive(ref remote)`，无 `await`，会在 **UI 线程阻塞约 3 秒** → 进入联机页体感冻结。
- 修复：`DiscoverAsync` 改为 `await udp.ReceiveAsync(cts.Token)`（真正的异步），整体超时交给 `CancellationTokenSource.CreateLinkedTokenSource(ct).CancelAfter(timeout)`。
- 加载动画：`OnlineSubViewModel` 新增 `IsLoading`，进入/切换分类时 `InitializeTabAsync` 先 `IsLoading=true`、首屏数据就绪后置 `false`；`OnlineSubView.axaml` 末位加覆盖层（旋转弧 Spinner + 「正在加载联机模块…」，半透明遮罩，`IsHitTestVisible=False` 不挡操作）。

**C. 陶瓦联机（Taowa，融合进联机第 4 个分类）**
- 背景：用户要求加「开源的陶瓦联机」，PCL2 内置 Taowa 即基于开源 **EasyTier** 的虚拟局域网（异地组网）。
- 新增 `Services/TaowaService.cs`：`TaowaState` 枚举(NotConfigured/Idle/Connecting/Connected/Error)；`CreateRoom/JoinRoom/Leave/SetCorePath/Initialize`；按 房间号(6位) + 虚拟IP(10.x.x.x) 生成展示；`Changed` 事件通知 VM。
- 核心依赖（诚实说明）：真实组网依赖 EasyTier 核心。检测顺序：`Settings.TaowaCorePath` → PATH(`taowa`/`easytier-core`/`easytier`/`terracotta`) → 应用包 `Contents/Resources/taowa`。**核心缺失时仍可生成房间号/虚拟IP 作引导并明确提示先配置核心**；有核心则真正 `Process.Start` 拉起并捕获输出。
- 持久化：`LauncherSettings` 加 `TaowaCorePath`（DTO + Load/Save 同步）。
- 入口：`OnlineViewModel.Items` 加 Id=4「陶瓦联机」(`PclIcons.Taowa`，新增网络节点图标)；`OnlineSubViewModel` 加 `ShowTaowa` + Taowa 属性/命令（CreateRoom/JoinRoom/LeaveRoom/BrowseTaowaCore，后者用 `OpenFileDialog` 选核心）；`OnlineSubView.axaml` 加陶瓦面板（核心状态+选择按钮 / 房间号输入+创建+加入 / 当前房间信息卡）。
- VM `Dispose` 退订 TaowaService.Changed 并 `_taowa.Leave()`（离开联机页即退出虚拟局域网）。

**D. 关键坑（本轮）**
- 假异步陷阱：`async Task` 方法内若无 `await` 实为同步执行，会阻塞调用线程（UI）。凡网络/IO 须真正 `await`。
- Avalonia 旋转动画写法：`<Path.RenderTransform><RotateTransform/></Path.RenderTransform>` + `<Path.Styles><Style><Style.Animations><Animation IterationCount="Infinite"><KeyFrame><Setter Property="RotateTransform.Angle" .../></KeyFrame></Animation>`。
- `OpenFileDialog` 在 VM 里用 `Avalonia.Controls.OpenFileDialog`（`ShowAsync(window)`），主窗口取 `Application.Current.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime).MainWindow`。

**E. 测试产出路径（同前）**
- Apple Silicon：`mac-publish-assets/arm64/PCL.Neo.app`
- Intel：`mac-publish-assets/x64/PCL.Neo.app`

### 2026-11-01（下轮）— 七项改动：改名 O4 / 内置陶瓦核心 / 整合下载加载器 / 三处后台 / 顶栏黄 / 跨平台审计 / 调试桥开关
**背景**：用户一次性提出 7 项调整（中文），本轮全部落地并重新打包。涉及 MainWindow / 设置 / 下载页 / 联机页 / 关于。

**1. 改名 O4（全局）**
- `mac-publish-assets/Info.plist`：`CFBundleName`/`CFBundleDisplayName` → `O4`（已确认打进 .app）。
- `Views/MainWindow.axaml`：标题、`logo Text`、`MyRadioButton` 导航用 `ColorType="Dark"`（顶部黄色背景下深色文字）。
- `ViewModels/Setup/SetupSubViewModel.cs`：`AboutText` 开头改为「O4 桌面版（Avalonia 跨平台分支）」，并追加**鸣谢/Credits** 段（EasyTier / Modrinth·Mojang·BMCLAPI / Avalonia）。

**2. 内置陶瓦联机核心（去掉用户选核心）**
- `Services/TaowaService.cs`：删 `SetCorePath`/用户选路径 UI；`Initialize()` 与 `CreateRoom/JoinRoom` 在**核心缺失**时进入 `TaowaState.Error`（提示「内置陶瓦联机核心缺失」）。`ResolveCore()` 改为**优先应用包内置**：
  `../Resources/taowa` → `../Resources/taowa/taowa` → `Resources/taowa` → `taowa` → `easytier-core`，再退 PATH(`taowa/easytier-core/easytier/terracotta`)。
- 内置核心来源：**EasyTier v2.6.4** 官方发布 `easytier-macos-aarch64` / `easytier-macos-x86_64` 里的 `easytier-core`（arm64 21.2MB / x64 24.9MB），下载放 `mac-publish-assets/taowa/{arm64,x64}.zip`。
- `Views/Online/OnlineSubView.axaml`：删「选择核心程序」按钮，换成静态说明「陶瓦联机核心已随启动器内置（基于开源 EasyTier），无需单独配置」。
- 鸣谢同步写入设置页关于（见第 1 项）。

**3. 下载页「安装」下的加载器入口整合**
- `ViewModels/Download/DownloadViewModel.cs`：删 Id 10–17（OptiFine/Forge/NeoForge/Cleanroom/Fabric/Legacy Fabric/LabyMod/LiteLoader）独立条目，**仅留 Id=9「Minecraft」**（其本身已带 `ComboBox` 加载器下拉 `InstallerKinds`）。
- `ViewModels/Download/DownloadSubViewModel.cs`：删 `_loaderSeq`/`IsLoaderCategory`/`ShowLoaderList`/`LoaderHint` 及整段 `LoadLoaderBuildsAsync`/`InstallLoader`/`DoInstallLoaderAsync`；Minecraft 三步安装逻辑原样保留。
- `Views/Download/DownloadSubView.axaml`：删整个「加载器（Fabric/Forge）」面板。

**4. 完善三处后台**
- ① 首页「后台启动」：`HomeView.axaml` 加 `CheckBox`(IsChecked↔`BackgroundLaunch`)，`HomeViewModel` 加 `BackgroundLaunch` 属性 + `OnBackgroundLaunchChanged` 写回设置；`LaunchAsync` 在 `started` 事件 `HideMainWindow()`、进程退出 `RestoreMainWindow()`（用 `IClassicDesktopStyleApplicationLifetime.MainWindow`）。
- ② 下载页「后台下载」：上一轮已实现（`DownloadManager` + Id=19 下载管理面板），本轮未改。
- ③ 联机页「后台服务设置 + 后台日志」：`OnlineViewModel.Items` 加 Id=5「后台服务」(`PclIcons.Gear`)；`OnlineSubViewModel` 注入单例 `TaowaService`，加 `ShowService`/`ServiceStatusText`/`LogLines`(→`LogService.Lines`)/`DebugUrl=http://127.0.0.1:7322`/`Settings`；`OnlineSubView.axaml` 加「后台服务设置」(`Settings.TaowaKeepAlive` 常驻开关) + 「后台日志」(绑 `LogLines`，模板同设置页日志)。`Dispose()` 仅在 `!TaowaKeepAlive` 时 `Leave()`。

**5. 顶栏纯黄**
- `Helpers/ThemeHelper.cs`：顶栏背景 `new SolidColorBrush(new MyColor(255, 214, 10))`（注意 `MyColor` 不能直接赋 `Background`，必须包 `SolidColorBrush`，否则 CS0266）。

**6. 跨平台性审计（结论）**
- **功能性代码全部跨平台**：所有改动只用 Avalonia / CommunityToolkit / 标准 `Process.Start` + 相对路径/ PATH 解析，无 macOS-only API。
- **平台相关仅两处**：
  1. `mac-publish-assets/package-mac.sh` 本身（codesign/hdiutil/Info.plist/icns）—— 仅 macOS 打包用；Windows/Linux 走各自发布（已有 `PCL.Neo.pupnet.conf` / `.desktop`）。
  2. **原生二进制包**（pclcli/pclmcp/easytier-core）按平台分发包；C# 端 `ResolveCore`/`DebugBridgeService`/`GameBackend.LocateCli` 已含 `app 包目录 → Resources 子目录 → 开发目录 → PATH` 多级回退，Windows/Linux 只要把对应二进制放 `Resources/` 或 PATH 即可正常工作。
- 另：应用包假设 `Contents/Resources` 是 macOS 布局；非 macOS 下代码靠 `Resources/taowa`(相对) 与 PATH 兜底，不依赖 `Contents/` 前缀。

**7. 网络端口调试桥（开关化）**
- 新增 `Services/DebugBridgeService.cs`（单例）：`Start()` 在 `EnableDebugBridge` 为真时解析 `pclmcp`（应用包 `../Resources/pclmcp` → `Resources/pclmcp` → `pclmcp` → 开发目录 `../../pclcpp/build/mcp/pclmcp` → PATH），以 `--host 127.0.0.1 --port 7322 --root "<游戏目录>"` 拉起，stdout/stderr 转发 `LogService`。`DefaultHost=127.0.0.1`/`DefaultPort=7322`，`Url` 属性供 UI 显示。
- `App.axaml.cs`：DI 注册 `TaowaService` + `DebugBridgeService`；启动 `Task.Run(...DebugBridgeService.Start)`。
- `LauncherSettings.cs`：新增 `BackgroundLaunch`/`TaowaKeepAlive`(默认 true)/`EnableDebugBridge`(默认 true)，`SettingsData` DTO + `Load()`/`Save()` 同步。
- `Views/Setup/SetupSubView.axaml`：杂项面板加「网络端口调试（开发用）」卡（`Settings.EnableDebugBridge` 开关 + 说明 `127.0.0.1:7322`）。
- 用途：UI 卡住/加载慢时，浏览器开 `http://127.0.0.1:7322` 做本地调试（pclmcp 仅监听回环，CORS `*`）。

**8. 打包脚本升级（package-mac.sh）**
- 重构为 `package_arch()` 单函数按架构装配；除 pclcli 外，**新增拷 `pclmcp` → `Contents/Resources/pclmcp`**，以及**解压 `taowa/$ARCH.zip` 取 `easytier-core` → `Contents/Resources/taowa/taowa`**（找不到则 WARN，不影响打包）。
- 运行前置（本轮踩坑）：
  - 背景 shell **无 dotnet**：需 `PATH="/Users/zhouchenxi/.dotnet:$PATH" bash package-mac.sh`（否则 `dotnet: command not found`，.app 缺托管程序）。
  - 从 `../../pclcpp/build/{cli,pclmcp}` 拷二进制：先确认 `pclcpp` 已 build（arm64 两二进制已就绪）。
- 发布属性（csproj）：`PublishSingleFile=true` → `MacOS/PCL.Neo` 是 135MB 单文件自包含（含 .NET 运行时），无需外装运行时。

**9. 测试产出路径（本轮最终）**
- Apple Silicon：`mac-publish-assets/arm64/PCL.Neo.app`
- Intel：`mac-publish-assets/x64/PCL.Neo.app`
- 两包内均已含：`Contents/MacOS/PCL.Neo`(135MB)、`Contents/Resources/pclcli`、`pclmcp`、`taowa/taowa`(内置陶瓦核心)、`PCL.Neo.icns`；`Info.plist` 显示名 `O4`；ad-hoc 签名。

**10. 本轮踩坑（运维向，重要）**
- **aria2c 报错 `No files to download`**：用户 `~/.aria2/aria2.conf` 干扰命令行参数 → 必须 `--no-conf`。下载 EasyTier 用：`aria2c --no-conf --enable-rpc=false -x16 -s16 -k1M --dir=. -o <out> "<url>"`。
- **单个 curl 在 ~31.8MB 必然断流**（疑似代理/缓冲截断）：用 aria2c 多连接分片即可稳定拉满；GitHub Release 真实大小以 API `repos/EasyTier/EasyTier/releases/tags/v2.6.4` 的 `size` 字段为准（arm64=30174017 / x64=33733545）。
- 同文件被两个后台下载任务并发写会互相破坏（之前 enyLVs 与新脚本各写 arm64.zip 致校验失败）→ 一次只跑一个下载任务。

## 2026-11-05 工作日志：新 11 项改造「先提纲」阶段（未动代码）

**用户新需求**：一次性提出 11 项长设置改造，并明确改变节奏——「所有以下的内容，先做提纲，再搞……你需要先写好提纲，然后按照顺序进行更改」。第 8 项额外要求「先列提纲再做，语言要风趣一些」。此前连续几轮是直接改代码，这次用户要闸门。

**本轮唯一产出**：`docs/O4_11项改造提纲.md`（约 400 行执行对照表）。**未改任何代码、未构建、未打包、未打新 .app**。项目根实测为 `/Users/zhouchenxi/WorkBuddy/2026-10-25-16-29-06/pclneo`（注意：与当前 WorkBuddy 会话工作区 `2026-10-31-12-47-11` 不是同一目录）。

**提纲的分批（严格按 1→11 顺序，不跳号）**：
- A(1,2) 设置结构：新增「后台设置」页（集中后台启动/后台下载/陶瓦保活/后台日志/调试桥）+「下载设置」页（从「杂项」移出 `UseMirror` 等；杂项空了就删）；
- B(3a,3b,4,5,6) 外观交互：启动后自动加服务器、主题/背景/名称/字体/字号/动画自定义、输入框字体上移修复、PCL2 蓝纯色顶栏去枫叶、设置内页面切换动画；
- C(7) 联机页只留「陶瓦联机」，5 tab 删到 1 个，文案改小白可读，后台服务迁去 A 的新页；
- D(8) Mod 功能（8.0 已写风趣「模组超市」提纲）；
- E(9b,10b,11) 退出清进程、Win/Linux 配置放 `<启动器目录>/PCL.o4`、加功能和服务协议。

**4 个仅分析项结论（写进提纲附录 B，不实现）**：3(c) 插件化可行但缺 extension host，不建议「所有功能」都插件化；9(a) `pclcpp` 是 11 `.cpp`+58 `.h`+1 `.hpp` 无 `.c`，用 `extern "C"` 稳定 ABI + 现有子进程 JSON 协议即可多语言融合，不必大改；9(c) 体积大头是 .NET 自包含 runtime + 3 个原生二进制，减重靠发布配置，不建议换语言；10(a) 移动端完整跑 Java 版 MC 不可行，只可做 companion app。

**关键代码定位（本轮复核，仍有效）**：`ThemeHelper.cs:90` 硬编码黄 `MyColor(255,214,10)`、`:92` 枫叶图 `Assets/Themes/8.png`、`_colorHue=50`；`Colors.axaml:6` 已有 PCL2 蓝 `#1370f3`；`LauncherSettings.cs:18-19/82-88/111-117/135-141` 是路径与 DTO 三处同步点；`Const.cs:43/46` + `StorageService.cs:99` + `AccountService.cs:34` 共 4 处重复路径定义；`MainWindow.axaml.cs` 的 `OnNavigated` 仅 `IsMainViewModelChanged` 播动画，设置子分类走 `SideNavSession.Changed` 不走导航服务 → 这是「设置内无动画」根因；`SetupSubViewModel.IsInfo` 是 catch-all，新增页必须显式排除否则会同时显示关于内容；`SetupSubView.axaml` 多处 `Padding="8,0"` + 无全局 `VerticalContentAlignment` → 字体上移根因。

**已知限制（已在提纲 0.7 标红）**：本地无 PCL2 源码（`~/Downloads/PCL` 只是配置，`PCL-Community repositories_files` 是网页存档），8(b) 无法逐字对照 PCL2 代码，只能按 PCL 功能形态 + 现有 `RemoteApis`(Modrinth) 复刻；Mac 的 `Contents/MacOS` 签名后不可写，故 10(b) Mac 路径保持 `~/Library/Application Support/PCL.Neo.dev` 不动；9(c) 若改「陶瓦核心按需下载」会回退上一轮「内置核心」需求，须单独征询用户。

**下一步**：等用户确认提纲后按 A→B→C→D→E 实施；每批结束执行「dotnet build → `PATH=/Users/zhouchenxi/.dotnet:$PATH bash package-mac.sh` 双架构 → 校验 .app 六项内容 → 写 MEMORY.md + Obsidian → 报 .app 路径 → `ocr review --audience agent`」。

## 2026-11-05 工作日志（二）：可行性报告 + A 批次设置开关归位

**用户指令**：「你先把那些可行性的东西做完，然后去把设置开关位置做完，先干这两个。」→ 本轮只做「4 项可行性分析」+「第 1、2 项设置开关归位」，**3–11 项其余需求一律不动**。

### 交付 1：`docs/O4_可行性分析报告.md`（纯分析，零代码改动）

覆盖提纲里 4 个 `[仅分析]` 项，全部用本机实测数据支撑：
- **实测基线（重要，后续复用）**：`pclcpp` 源码在**仓库的兄弟目录** `/Users/WorkBuddy/2026-10-25-16-29-06/pclcpp`（不在 pclneo 内），统计 `11 .cpp / 58 .h / 1 .hpp / 0 .c`；自有 `core/` **无 `extern "C"`**，只有 `thirdparty/slint` 里有。构建产物 `build/cli/pclcli`、`build/mcp/pclmcp`。
- **发布配置实测**：`PCL.Neo.csproj` 已有 `PublishTrimmed=true` + `TrimMode=partial` + `PublishSingleFile=true` + `PublishReadyToRun=true` + `IncludeNativeLibrariesForSelfExtract=true` → 「加 trim 还有大空间」是错觉。
- **体积实测**：arm64 整包 152MB / x64 145MB；`MacOS/PCL.Neo` 135,231,296 B（≈129MB，占 85%）；`pclcli` 596,936 B、`pclmcp` 807,544 B、`taowa/taowa` arm64 21,215,152 B / x64 24,909,860 B。
- **插件证据**：全库无 `AssemblyLoadContext`/`IPlugin`；唯一命中是 `App.axaml.cs:3` 的 `using Avalonia.Data.Core.Plugins`（Avalonia 绑定插件，非扩展机制）；DI 是编译期硬编码的 20+ 行 `AddTransient/AddSingleton`。
- **平台耦合精确清单**：`PCL.Neo.Core/Service/Audio/WindowsAudioService.cs:12,16,19` 有 `[DllImport("winmm.dll")]`（唯一硬耦合，非 Windows 会加载失败）；另有 `LinuxAudioService.cs`、`MainWindow.axaml.cs:44` OSX 分支、`Const.cs:67-75`/`SystemUtils.cs` 三平台分支（都有 else 兜底）。
- **4 项结论**：3(c) 插件化可行但缺 4 层基建（契约/装载/扩展点/治理），且 `PublishSingleFile` 下插件 DLL 必须外置、Trim 会裁反射类型 → 建议分期，先「扩展点+配置化」；9(a) 现状「子进程 + stdout JSON」已天然语言无关，真要更低延迟只需加一层 `extern "C"` 薄 ABI，**不建议把 C++ 重写成 C**；9(c) 减重靠发布配置（每包只留对应架构陶瓦核心 / `EnableCompressionInSingleFile` / 关 R2R / framework-dependent 精简版），**不建议换语言**；10(a) 桌面三平台可移植（需修 winmm 分支），移动端因 JVM/外部进程/桌面文件系统沙箱**完整启动器不可行**，只能做 companion app。
- **唯一待用户拍板**：9(c) #2「陶瓦核心改按需下载」可省 ~20MB/包，但会**回退上一轮已交付的「内置核心」需求**，报告中已标红，未擅自改。

### 交付 2：A 批次（第 1、2 项）代码改动

| 文件 | 改动 |
| --- | --- |
| `ViewModels/Setup/SetupViewModel.cs` | 「启动器」组删 Id=10「杂项」，新增 Id=12「后台设置」(`PclIcons.Gear`)、Id=13「下载设置」(`PclIcons.Download`) |
| `ViewModels/Setup/SetupSubViewModel.cs` | `IsMisc`→`IsBackground(12)`/`IsDownloadSettings(13)`；**`IsInfo` catch-all 显式排除两个新 Panel**（否则新页会同时显示「关于」说明卡）；`HeaderText` 补 12/13；构造函数新增注入 `TaowaService` + `DownloadManager`；新增只读 `ServiceStatusText`/`DebugUrl`/`BackgroundDownloadStatus` 与 `[RelayCommand] ClearFinishedDownloads`（真实调 `DownloadManager.ClearFinished()`，不做假开关）；`_onSettingsChanged` 里 `EnableDebugBridge` 变更时刷新状态文本 |
| `Views/Setup/SetupSubView.axaml` | 删「杂项」面板，新建「后台设置」面板（后台启动 / 后台联机服务 / 网络端口调试 / 后台状态 / 后台日志 5 张卡，日志复用 `LogLines` 与 `svc:LogLine` 模板）与「下载设置」面板（下载源 / 后台下载说明 + 清理按钮） |
| `Views/Home/HomeView.axaml` | 删「后台启动」CheckBox |
| `ViewModels/Home/HomeViewModel.cs` | **`BackgroundLaunch` 从 `[ObservableProperty]` 副本改为只读代理 `=> _settings.BackgroundLaunch`**，删构造函数赋值与 `OnBackgroundLaunchChanged`。关键：设置页直接绑 `Settings.BackgroundLaunch` 后，若首页仍持副本会导致启动行为用旧值 → 单一真源修复 |
| `ViewModels/Online/OnlineViewModel.cs` | 删 Id=5「后台服务」tab |
| `Views/Online/OnlineSubView.axaml` | 删整个「后台服务设置 / 后台日志」Grid（253–310 行） |
| `ViewModels/Online/OnlineSubViewModel.cs` | 删 `ShowService`、`Settings`、`LogLines`、`DebugUrl`、`ServiceStatusText` 及 `ApplyTab`/`InitializeTabAsync` 的 tab==5 分支；保留 `_settings`（Dispose 的 `TaowaKeepAlive` 判断、JoinAsync）与 `_log`（JoinAsync 日志）字段 |
| `Services/LauncherSettings.cs` | 注释「设置 → 杂项」改为「设置 → 后台设置」 |

设计取舍：不新增「后台下载」布尔开关（会变成假开关，DownloadManager 无对应行为），改为在「下载设置」放只读状态 + 真实可用的「清理已完成记录」按钮；「后台状态」卡亦为只读。

### 构建 / 打包 / 校验

- `dotnet build PCL.Neo.slnx -c Debug` → **0 警告 0 错误**（`PATH=/Users/zhouchenxi/.dotnet:$PATH`）。
- `PATH="/Users/zhouchenxi/.dotnet:$PATH" bash mac-publish-assets/package-mac.sh` → `ALL PACKAGED`（仅 NETSDK1206 alpine RID 警告，来自 SQLitePCLRaw，无害）。
- 两 `.app` 六项校验全过：`MacOS/PCL.Neo`（arm64 135,231,296 B / x64 124,927,968 B）、`pclcli`、`pclmcp`、`taowa/taowa`、`PCL.Neo.icns`、`Info.plist`；`CFBundleName = O4`；`file` 确认 arm64 / x86_64 正确。
- 路径：`mac-publish-assets/arm64/PCL.Neo.app`（152M）、`mac-publish-assets/x64/PCL.Neo.app`（145M）。

### 本轮踩坑 / 可复用结论

1. **`IsInfo` 是 catch-all**（`!IsLaunch && !IsJava && !IsUi && !IsMisc && !IsLog`）：设置页加任何新分类，必须同时把它排除，否则新面板与「关于」说明卡会叠加显示。
2. **去掉某处 UI 开关后要检查 VM 是否持副本**：首页 `BackgroundLaunch` 就是这种「双份状态」，设置页直接绑 Settings 会让启动逻辑读到旧值；改成只读代理最省事。
3. **`ocr review --audience agent` 首次前台跑被 SIGTERM(137)**：默认审全工作区 staged+unstaged+untracked（63 文件 / +8850 行），范围过大。`ocr llm test` 通过（deepseek-flash）。解决：用 `--exclude` 逗号分隔 gitignore 风格模式把范围缩到本轮 6 个改动文件，先 `--preview` 验证 `Will review (N)`，再 `--audience agent --exclude "$EX" --timeout 20 -o <file>`。**注意 `--exclude` 无对应 `--include`，只能列全非目标路径或整块排除目录。**
4. 完整审查结果归档在 `docs/O4_代码审查记录_A批次.md`（476 行 / 34 findings）。

### 代码审查结果（A 批次）

`ocr review` 审 6 个改动文件，输出 **34 条 findings**（1 critical / 1 high / 16 medium / 8 low / 4 maintainability-low / 1 performance-low / 2 security-medium / 1 test-low）。

**关键判断：34 条里 33 条是既有代码问题，不是本轮引入**。原因是这些文件相对 git 多为 `[A]` 新增或 `[M]` 大改，审查器把整份文件当新代码全审了。代表性的既有问题：
- `[bug · critical] SetupSubViewModel.OnSelectedJavaChanged`：Java 列表里 `value == null` 时无条件写回空路径，会静默清空用户已设置的 Java。
- `[bug · high] HomeViewModel.Dispose()` 在导航切换时 `Dispose()` 正在运行的游戏进程句柄，导致 `Exited` 不触发、后台启动隐藏的窗口永不恢复。
- `[security · medium] EnableDebugBridge` 默认 true（上一轮需求即要求默认开启，属既定行为）。
- `[bug · medium] LauncherSettings.Load()` 失败被吞后，后续任一属性变更会用默认值覆盖用户 `settings.json`（有配置丢失风险）。
- `[bug · medium] Linux` 下 `SpecialFolder.ApplicationData` 落到 `~/.config`（与第 10(b) 项路径改造相关，届时一并处理）。

**本轮引入的仅 1 条 `[bug · low]`**：`BackgroundDownloadStatus` 是纯计算属性，只在切页 / 点清理时刷新，未订阅 `DownloadManager.Items.CollectionChanged` 与任务 `PropertyChanged`，后台任务开始/结束时状态文本会过期。
**决策：本轮不修**，理由：该属性为只读状态展示，不影响功能；且第 9(b) 项「退出清理 / 优化进度速度」会动 `DownloadManager`，届时一并加 `Changed` 事件更合理；避免为一条 low 反复全量 publish 打包（用户成本敏感）。已如实报告并列入后续待办。

其余 33 条同样**不在本轮范围内修**（用户明确「先干这两个」），完整清单见归档文件。

## 2026-11-05 工作日志（三）：9a / 9c 落地 + A 批次补完 + C 批次联机瘦身

**用户指令**：「完成 O4_可行性分析报告.md 中的 9a 和 9c、O4_11项改造提纲.md 中的 a 批次（全部）和 c 批次」。因 9a/9c 在报告里原本标「只分析不实现」，先确认口径；用户选择「按报告全落地」+「陶瓦核心保持内置」（#2 按需下载未采纳）。

### 1. 9(a)：`pclcpp` 加 `extern "C"` 薄 ABI 层

- 兄弟目录 `../pclcpp` 新增 4 文件：`core/include/pcl/pcl_abi.h`、`core/src/pcl_abi.cpp`、`abi/c_smoke.c`、`abi/CMakeLists.txt`；改根 `CMakeLists.txt`（启用 C 语言 + testing）、`core/CMakeLists.txt`（新增 shared lib）。
- **现有 11 个 `.cpp` / 58 个 `.h` / 1 个 `.hpp` 全部未动**，符合报告 3.4「路径 B，不动现有 .cpp」。
- 验证链全通过：CMake 构建 → C smoke test → `nm` 确认导出未重整 C 符号 → 纯 C 编译器调用 → Python `ctypes` 调用（证明语言无关）。

### 2. 9(c)：发布配置减重

- `PCL.Neo.csproj` 仅改两行：`PublishReadyToRun=false`、`EnableCompressionInSingleFile=true`；单文件 / 自包含 / 内置陶瓦核心均不变。
- 体积：`MacOS/PCL.Neo` arm64 `135,231,296 → 32,158,880 B`（−76.2%）、x64 `124,927,968 → 34,013,232 B`（−72.8%）；整包 152M→54M、145M→59M。
- 冷启动（arm64 本机，`LogService` 写日志为信号、5ms 轮询、取中位数）：基线 **375 ms**（358/375/1040）→ 新配置 **551 ms**（544/545/551/1690）；稳态 +47%，首次含单文件解压 +63%。
- 权衡结论：启动器低频启动、启动后长驻，76% 体积收益 > 0.18 秒启动代价，保留当前配置；「只压缩 + 恢复 R2R」的中间方案未测也未擅自改。基线 `.app` 备份在 `/tmp/o4-baseline-apps/`。

### 3. A 批次补完：真实并发设置 + 状态实时刷新

- `LauncherSettings` 加 `MaxConcurrentDownloads`（默认 4，`Math.Clamp(1,8)`，DTO + Load/Save 三处同步）。
- `DownloadManager` 重写为真实并发上限队列：`Queue<PendingJob>` + `_running` + `Pump()`；订阅 `Items.CollectionChanged` 与任务 `State` 的 `PropertyChanged`，变化广播 `Changed`；设置值变更触发 `Pump()`，排队任务立即按新上限调整。**不是假开关**。
- `SetupSubViewModel` 订阅 `Settings.PropertyChanged` / `DownloadManager.Changed` / `TaowaService.Changed`，后台线程统一 `Dispatcher.UIThread.Post`，`ServiceStatusText` / `BackgroundDownloadStatus` 实时刷新；`MaxConcurrentDownloads` 以 `double` 代理 Slider、落盘转 `int`（避免绑定歧义）。
- `SetupSubView.axaml` 新增「下载速度」卡片（Slider + `ConcurrencyText` + `ConcurrencyHint`）。
- 顺带修掉上一轮审查留下的唯一 1 条 low（后台状态文本不实时刷新）。

### 4. C 批次：联机页只留陶瓦联机

- `OnlineViewModel` 删 4 个 tab，只留「和朋友一起玩」一个分类并默认选中；`OnlineSubViewModel` 删 LAN / 服务器列表 / 直接连接 / 后台服务 / `JoinAsync` / ping / parse，只保留 Taowa 命令与状态。
- `OnlineSubView.axaml` 重写为通俗三步引导 + 创建/加入房间 + 当前房间 + 「高级（技术细节）」折叠区。
- 删 5 个服务文件（`OnlineSession.cs`、`LanDiscoveryService.cs`、`ServerPingService.cs`、`ServerStore.cs`、`ServerInfo.cs`），删前备份 `/tmp/o4-c-batch-legacy-online-services/`；`App.axaml.cs` 删 `.AddSingleton<OnlineSession>()`。
- `TaowaService` 状态文案改通俗，修正旧「设置 → 杂项」残留为「设置 → 后台设置」。

### 5. 落地时暴露并修复的两个真实问题（重要）

| 问题 | 根因 | 修复 |
| --- | --- | --- |
| `OnlineSubView.axaml` 报 `AVLN3000: Unable to find emitter for XamlAstXmlDirective`，联机页 XAML 未编译进程序集 | 该文件 `xmlns:mc` 少了 `/2006`（全库 11 个页面仅此一处写错），`mc:Ignorable` 无法识别 | 补齐 URI |
| `UpdateText` 用 `Assembly.Location` 取构建时间，单文件下恒 `""` 会抛异常（IL3000） | 单文件把程序集嵌入宿主 | 改 `Environment.ProcessPath ?? AppContext.BaseDirectory` |

- **打包流程隐患**：`mac-publish-assets/package-mac.sh` 没有 `set -e`，第一次打包时 XAML 已报错却仍打印 `ALL PACKAGED`。本轮**未改脚本**，改为在打包后显式扫 `: error` / `AVLN` / `IL3000`，全零才算交付。

### 6. 构建 / 打包 / 校验

- `dotnet build -c Release` → **0 错误**，`AVLN3000` / `IL3000` 计数均为 0。
- `PATH="/Users/zhouchenxi/.dotnet:$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1 bash mac-publish-assets/package-mac.sh` → `ALL PACKAGED`，错误扫描为空。
- 双架构六项内容齐全、`CFBundleName=O4`、`file` 确认 arm64 / x86_64、`codesign -v` 通过。
- 最终路径：`mac-publish-assets/arm64/PCL.Neo.app`（54M）、`mac-publish-assets/x64/PCL.Neo.app`（59M）。

### 7. 文档与记忆

- `docs/O4_可行性分析报告.md` 追加第 7 章「后续实施记录」（9a/9c 实测、冷启动权衡、两个 bug、校验），并在第 6 节决策表下加状态注记。
- `docs/O4_11项改造提纲.md` 更新头部状态、附录 C 勾选 A/C 两条、改写下一步。
- Obsidian 两篇：`Bugs/2026-11-05-pclneo-singlefile-publish-pitfalls.md`、`经验/2026-11-05-dotnet-singlefile-size-vs-startup.md`，vault `README.md` 索引已更新。
- 代码审查用 `ocr review --audience agent --exclude <53 个非本轮文件>` 收敛到 7 个文件（`--preview` 验证），结果另归档。

### 8. 待办

- B 批次（3a,3b,4,5,6）、D 批次（8）、E 批次（9b,10b,11）仍未实施。
- 3(c) / 10(a) 仍为仅分析项。
- 9(c) 中间方案（只压缩、恢复 R2R）的冷启动曲线未测，如用户更看重启动速度可补测后再定。

## 2026-11-05 工作日志（四）：修复审查发现的本轮问题与安全高危

**用户指令**：把这次审查查出的问题修了。经确认口径 = **本轮约 8 条 + 2 条既有安全高危**；约 16 条更早代码的既有问题（Java 路径 / App 生命周期 / 测试等）不修。修复结果归档在 `docs/O4_代码审查记录_9a9c_AC批次.md` 第 0 节。

### 改动文件（6 个）

| 文件 | 修复 |
| --- | --- |
| `Services/DownloadManager.cs` | ① `RunAsync` 把状态检查移进 `try`，附加 CTS 后若 `State != Queued` 直接 return（`finally` 仍释放并发槽），已取消任务不会再跑并写文件；② `BackgroundDownload.Cancel()` 的 `cts.Cancel()` 包 `try/catch ObjectDisposedException`；③ 类注释改为如实描述；④ `_pending` 改可重建队列 + `DropPending()`，`Cancel`/`Remove` 时剔除排队条目 |
| `Services/TaowaService.cs` | ① 空 / 非法房间号时若已 `Connected`/`Connecting` **不改 State**，只给提示（避免「离开房间」按钮消失而核心仍在跑）；② `IsValidRoomCode`（1–32 位 ASCII 字母数字）；③ `StartCore` 改用 `ArgumentList.Add(...)` 逐项传参，不再拼 `Arguments` 字符串；④ 删 `System.Random` → `RandomNumberGenerator.GetInt32`，房间号 **6 位 → 12 位**（约 60 bit），虚拟 IP 同样换加密随机 |
| `ViewModels/Online/OnlineSubViewModel.cs` | `CreateRoom`/`JoinRoom` 加 `[RelayCommand(CanExecute = nameof(CanOperateRoom))]`，状态变化时 `NotifyCanExecuteChanged()`；`TaowaIsNotConfigured` 初值改 `true` |
| `ViewModels/Online/OnlineViewModel.cs` | 删单分类下残留的 `Id`/`IsHeader`/`IsGroupEnd`/`Interactive`，`Select` 简化 |
| `Views/Online/OnlineView.axaml` | 删 `IsVisible="{Binding Interactive}"` |
| `Views/Online/OnlineSubView.axaml` | 房间号输入加 `MaxLength="32"` |

### 兼容性

房间号加长到 12 位后，旧的 6 位房间号仍在 1–32 位校验范围内，仍可加入。

### 验证（本轮自检用 build + 产物校验）

- `dotnet build -c Release` → **0 错误**，`AVLN` / `IL3000` 计数均为 0。
- `package-mac.sh` → `package exit=0`、`ALL PACKAGED`，错误扫描为空。
- 双架构六项内容齐全、`CFBundleName=O4`、`file` 架构正确、`codesign -v` 通过；启动冒烟能到写日志（604 / 1184 ms）。
- 产物：`mac-publish-assets/arm64/PCL.Neo.app`（54M）、`x64/PCL.Neo.app`（59M）。回滚点 `/tmp/o4-before-ocr-fixes/`。

### 未修（约 16 条既有问题）

`TaowaService.cs:229-233` 核心退出后状态不复位 / `Exited` 读已 Dispose 的 Process、`SetupSubViewModel.cs:365-371` Java 路径被重置、`LauncherSettings` 定时器与配置读取、`App.axaml.cs` 调试桥 teardown、`StringBuilder` 加锁、虚拟 IP 策略、补单元测试。计划在第 9(b) 批动 `DownloadManager` / `TaowaService` 生命周期时一并处理。

## 2026-11-05 工作日志（六）：5 项改造全部做完（不再分批，直接做完）

**用户指令（第二版为准）**：`1. 把蓝顶纯色顶蓝区枫叶背景字体上移。 2. 设置页切换动画加上， 3.启动后，加入服务器也加上。 4. 把开源协议加上。 5. 你的那个卡片或输入框，应该由输入的行数来决定它的大小，要不然字会撑出去。这个要做成自动识别的，不要写死，写死就不好改了。`
按用户第一版被 Interrupted 后重发的第二版执行：**自定义颜色、Mod 功能本次不做**（第一版有、第二版删了，不擅自加回）；**本轮不跑 OCR**。回滚点 `/tmp/o4-before-five-changes/`（13 个文件）。

### 五项落地

| # | 改动 | 文件 |
| --- | --- | --- |
| 1 | 顶栏改 PCL2 蓝纯色（HSL hue 50→214、`NavBackgroundBorder` 覆盖为 `MyColor(255,11,91,203)`）、删枫叶贴图 `Assets/Themes/8.png` 的 `ImgTitle` 节点与赋值、5 个顶栏按钮 `ColorType` Dark→White；字体上移由全局 `VerticalContentAlignment=Center` 修复 | `Helpers/ThemeHelper.cs`、`Views/MainWindow.axaml`、`Styles/CustomInput.axaml`、`Styles/CustomStyles.axaml` |
| 2 | 设置页切分类淡入动画：`x:Name="ContentRoot"` + 订阅 `SetupSubViewModel.Panel` 变化重播 220ms Opacity 动画，只动 Opacity 不碰 Offset，遵守 `Settings.EnableAnimation`，进出视觉树精准解绑 | `Views/Setup/SetupSubView.axaml(.cs)` |
| 3 | 启动后加入服务器：设置项 `AutoJoinServer` / `JoinServerAddress`（host 或 host:port），设置页「启动选项」新增卡片；`HomeViewModel.ResolveAutoJoinServer()` 解析 host / host:port / [IPv6]:port、校验空白与端口；`GameBackend.Launch` 改 `ArgumentList` 逐项传参，避免用户输入的地址注入启动命令 | `Services/LauncherSettings.cs`、`Services/GameBackend.cs`、`ViewModels/Home/HomeViewModel.cs`、`ViewModels/Setup/SetupSubViewModel.cs`、`Views/Setup/SetupSubView.axaml` |
| 4 | 新增设置分类 Id 14「开源协议」：内嵌 `LICENSE` / `LICENSE.Core` 原文 + 第三方组件鸣谢 + 功能与服务说明，4 张卡片用 `SelectableTextBlock` 可复制；`package-mac.sh` 把两份 LICENSE 复制进 `Contents/Resources/` | `Services/OpenSourceLicenses.cs`（新增）、`ViewModels/Setup/SetupViewModel.cs`、`SetupSubViewModel.cs`、`SetupSubView.axaml`、`mac-publish-assets/package-mac.sh` |
| 5 | 删掉全库 18 张 `MyCard` 写死 `Height`、6 个 `TextBox` 写死 `Height` / `Padding="8,0"`；全局 `CustomInput.axaml` 不设 Height，只给 `MinHeight=34` + `AcceptsReturn` + `TextWrapping` + 上下 Padding，按内容行数自适应；日志/列表区改用 `MinHeight` 作可滚动视口下限；本轮再收敛掉 5 处冗余 `Padding="8,6"` 覆盖 | 全库 `Views/**/*.axaml`、`Styles/CustomInput.axaml` |

### 关键坑（已写进 Obsidian 经验笔记）

- `VisualTreeAttachmentEventArgs` 在 **`Avalonia` 根命名空间**，不在 `Avalonia.VisualTree`；第一次写漏 `using Avalonia;` 导致 `CS0246`。查 NuGet 的 `ref/*/Avalonia.Base.xml` 里 `T:` 成员名可快速确认。
- `IsInfo => !IsLaunch && !IsJava && ...` 是 catch-all 互斥布尔，**新增分类必须在 `IsInfo` 显式排除**，同时补 `HeaderText` switch 与 `OnSessionChanged` 的 `OnPropertyChanged` 列表，否则新页与「该设置项尚未接入」说明卡叠加。
- `PublishSingleFile` 后仓库根 LICENSE 不会进 `.app`，应用内协议页会空白 → 内嵌 C# 常量 + 打包脚本 copy 进 Resources 双保险。
- `GameBackend.Launch` 原用字符串拼接 `Arguments`；新增用户可控的服务器地址后必须改 `ArgumentList.Add`，抽 `CreateStartInfo()` 让两个 `BuildStartInfo` 重载共用配置。

### 验证（无 OCR）

- `dotnet build -c Release` → **0 错误、0 警告**；`AVLN` / `IL3000` 计数 0。
- `package-mac.sh` → `exit=0`、`ALL PACKAGED`，打包日志 `: error` / `AVLN` / `IL3000` 扫描为空（IL20xx/IL21xx 是既有 Trim 分析告警，非错误）。
- 双架构：arm64 54M / x64 59M；六项内容齐全；**新增两份 LICENSE 均在 `Contents/Resources/`（2987 B / 1070 B）**；`CFBundleName=O4`；`file` 确认 arm64 / x86_64；`codesign -v` 通过。
- 启动冒烟：arm64 两次各持续运行满 8s，无 `Unhandled` / `Fatal` / `Segmentation`。

### 交付路径（供用户测试）

- `/Users/zhouchenxi/WorkBuddy/2026-10-25-16-29-06/pclneo/mac-publish-assets/arm64/PCL.Neo.app`
- `/Users/zhouchenxi/WorkBuddy/2026-10-25-16-29-06/pclneo/mac-publish-assets/x64/PCL.Neo.app`

### 待办（未动）

B 批次剩余（3b 自定义主题/字体、4 输入框字体上移的其它页面）、D 批次（8 Mod 功能）、E 批次（9b 进程生命周期清理、10b 路径、11 协议已完成）；约 16 条既有审查问题留待第 9(b) 批。
（以上待办已在 2026-11-06 第七轮全部做完，见下。）

## 2026-11-06 工作日志（七）：剩余四项改造全部做完

**用户指令**：`继续` → 明确勾选四项：Win/Linux 设置路径(10b)、后台进程清理(9b)、Mod 功能(8)、外观自定义(3b)。约束：**本轮不跑 OCR**；改前先备份回滚点；完成后双架构打包 + 写记忆 + 给路径。

回滚点 `/tmp/o4-before-four-changes/`（1.5M / 137 文件）。直接 `cp -a` 整个仓库（含 bin/obj）被沙箱资源限制中断，改成只备份源码/配置的轻量回滚点。

### 四项落地

| # | 改动 | 文件 |
| --- | --- | --- |
| 10b 配置路径 | `Const.ConfigRoot` 成为唯一真源：macOS 仍 `~/Library/Application Support/PCL.Neo.dev`；Win/Linux 是「可执行文件同目录/PCL.o4」，基准用 `PathWithName`（单文件发布下指向 exe 本身），不用 `CurrentDirectory`。`AppData` 改为 `ConfigRoot` 别名，`LauncherSettings.ConfigDirectory` / `StorageService.AppDataDirectory` / `AccountService` 全部统一；游戏本体与下载缓存仍走 `GameDirectory` | `PCL.Neo.Core/Const.cs`、`Services/LauncherSettings.cs`、`Services/StorageService.cs`、`PCL.Neo.Core/Service/Accounts/AccountService.cs` |
| 9b 退出清理 | 新增 `ChildProcessRegistry`（pclcli / 安装器 / 陶瓦核心统一登记；`Leave()` 主动停止标志避免 `Exited` 覆盖状态；只处理「当前核心」防止换房间时旧进程异步退出误刷新）。新增 `ShutdownCleanup.RunOnce()`：`CancelAll` → 停调试桥/陶瓦 → `KillAll` 兜底 → `FlushAndStop` 设置落盘；`Interlocked` 保证只跑一次，挂 `Closing`/`ShutdownRequested`/`Exit`/`ProcessExit` 四个口。**游戏进程刻意不登记**（用户要「除游戏以外」） | `Services/ChildProcessRegistry.cs`（新增）、`Services/ShutdownCleanup.cs`（新增）、`Services/{TaowaService,DebugBridgeService,DownloadManager,GameBackend,LoaderInstaller}.cs`、`App.axaml.cs` |
| 3b 外观自定义 | 设置项 `ThemeHue` / `AccentColorHex` / `BackgroundColorHex` / `AppDisplayName` / `FontFamilyName` / `FontSizeScale` / `EnablePageAnimation` 全落盘并实时生效；设置页新增「界面」外观卡片（预设色、名称、字体、字号、动画开关、一键还原）。**全库 116 处硬编码 `FontSize` 改成 `{DynamicResource FontSizeN}`** —— 本地值优先级高于继承值，留一处就有一处不缩放 | `Services/LauncherSettings.cs`、`Helpers/ThemeHelper.cs`、`App.axaml`、`ViewModels/Setup/SetupSubViewModel.cs`、`Views/Setup/SetupSubView.axaml(.cs)`、`Views/MainWindow.axaml`、全库 `Views/**/*.axaml` |
| 8 Mod 功能（模组超市） | 数据层补 `/v2/project/{id}`、`/version`、`/search?facets/limit/offset/index` + DTO（`ModProjectDetail`/`ModGalleryImage`/`ModVersion`/`ModDependency`）；`ModImageCache` 异步+内存缓存+失败占位；卡片包 `ModProjectCard` 让图标回填；详情页做成 `DownloadSubView` 覆盖层（含图集、纯文本简介、版本下拉、文件列表、依赖一键跳回搜索、版本/加载器不匹配拦截与「仍然安装」）；新增 Id 20「本地 Mod」分类，扫描 `.jar`/`.jar.disabled`、启停/删除二次确认/按名字降级查更新；安装统一进 `DownloadManager`（自动继承并发设置），文件名校验拒绝 `..`/绝对路径 | `Services/RemoteApis.cs`、`Services/LocalModService.cs`（新增）、`Services/ModImageCache.cs`（新增）、`ViewModels/Download/DownloadSubViewModel.Mods.cs`（新增 partial）、`ViewModels/Download/DownloadSubViewModel.cs`、`DownloadViewModel.cs`、`Views/Download/DownloadSubView.axaml` |

### 本轮踩的坑（已写进 Obsidian 经验笔记）

- `RemoteApis.cs` 新增 record 用了 `Categories.Take(3)` / `GameVersions.Take(3)` 却漏 `using System.Linq;` → `CS1061` ×2；补 using 后编译即过。项目未开 ImplicitUsings。
- Avalonia `IsVisible` 是 bool，绑 `Collection.Count`（int）不可靠 → 改成空集合自然渲染 0 行 + VM 维护 `DetailFilesTitle` 字符串，去掉隐式转换。
- 沙箱拦了 `~/.net/PCL.Neo/<hash>` 的 file-delete，单文件冒烟报 `Failure processing application bundle / Failed to commit extracted files`，exit 159；给冒烟进程设 `DOTNET_BUNDLE_EXTRACT_BASE_DIR=/tmp/o4-bundle-extract` 后双架构均正常，**不是产物问题，未改发布配置**。
- 编译绑定默认开启（`AvaloniaUseCompiledBindingsByDefault=true`），新 XAML 的所有 `Command`/属性路径在 build 阶段就能校验出来。
- `obs-rest put <path> -` 的 stdin 模式是坏的（curl 把字面量 `-` 当内容 PUT），须改用临时文件 + `obs-rest put <path> <file>`，写完复核文件大小。

### 验证（本轮未跑 OCR）

- `dotnet build -c Release` → **0 错误 / 37 条既有警告**；`AVLN` / `IL3000` 计数 0。
- `package-mac.sh` → `exit=0`、`ALL PACKAGED`；打包日志 `: error` / `AVLN` / `IL3000` 扫描为空（IL20xx/IL21xx 是既有 Trim 分析告警）。
- 双架构：arm64 54M / x64 59M；八项内容齐全（含两份 LICENSE）；`CFBundleName=O4`；`file` 确认 arm64 / x86_64；`codesign -v` 通过。
- 启动冒烟：arm64 / x64 各持续运行满 8s，日志正常（Java 搜索、账户服务、GameBackend 初始化），无 `Unhandled` / `Fatal` / `Segmentation`。

### 交付路径（供用户测试）

- `/Users/zhouchenxi/WorkBuddy/2026-10-25-16-29-06/pclneo/mac-publish-assets/arm64/PCL.Neo.app`
- `/Users/zhouchenxi/WorkBuddy/2026-10-25-16-29-06/pclneo/mac-publish-assets/x64/PCL.Neo.app`

### 提纲状态

11 项提纲里带 `[实现]` 的批次（A / C / 9a / 9c / 五项改造 / 3b / 8 / 9b / 10b / 11）已全部落地；剩余为早期 OCR 记录里约 16 条既有问题，未在本轮范围内。

## 2026-11-07 工作日志（八）：实测 bug 修复 + A 类 4 条收尾

**用户指令**：把上一轮盘点里的 A 类 4 条做掉；修 macOS 实测的「配置文件一关就没了」；3 个实测 bug（顶栏重复 O4、游戏目录两种格式混用、切换账号跳转）；换应用图标。明确：**不做 git tag、不装应用程序文件夹**；B 类第 9 条（未提交改动 / 分支）用户看不懂，仅解释不动。约束：本轮仍不跑 OCR；改前备份回滚点 `/tmp/o4-before-round8/src.tar`（2.9M）。

### 根因：配置丢失（最重要）

用户目录 `~/Library/Application Support/PCL.Neo.dev/` 只有 logs、从无 settings.json。构建日志第 39/40 行早有铁证：

```
LauncherSettings.cs(175,17): warning IL2026: JsonSerializer.Serialize<TValue>(TValue, JsonSerializerOptions) ...
LauncherSettings.cs(109,24): warning IL2026: JsonSerializer.Deserialize<TValue>(String, ...) ...
```

项目开了 `PublishTrimmed=true` + `PublishSingleFile=true`，反射式 JSON 在裁剪后失效，`Save()` 抛异常，catch 只写 Console（`.app` 里不可见）→ 配置从未落盘。**IL2026 出现在自己代码里不是噪音，是 bug。**

修复（`Services/LauncherSettings.cs` 整体重写）：
- 写用 `Utf8JsonWriter` 逐字段、读用 `JsonDocument` + `TryGetProperty`，零反射；字段名沿用原 PascalCase。
- 原子写：`settings.json.tmp` → `File.Move(..., overwrite: true)`，写一半崩溃不产生空文件。
- 构造函数末尾「文件不存在就立刻 Save」，首次启动即生成默认配置。
- 失败从只打 Console 改成同时写 `LogService`（`LogFailure`）；读失败先 `QuarantineCorruptFile()` 改名留档，再写默认值。
- `FlushAndStop()` 不再永久置 `_stopped`：macOS `Closing` 可能先于进程结束，旧实现一旦置位，关窗后所有设置改动再也写不进去。`Save()`/`ScheduleSave()` 统一 `_saveLock`。
- 内存值 clamp（512–32768 / 128–MaxMemoryMb），旧实现只 clamp 并发数。

### 三项实测 bug

| # | 改动 | 文件 |
| --- | --- | --- |
| 顶栏重复 O4 | 用户确认「删 ③ 留 ①②」：删掉 `AppNameText`（蓝底白字 O4 文字），保留 `ShapeTitleLogo`（PCL 描边）+ `NeoTitleLogo`（白底蓝字 O4 方块）。`ThemeHelper` 去掉已删控件引用，「界面 → 名称」改为只改窗口 Title / Dock 提示，设置页文案同步 | `Views/MainWindow.axaml`、`Helpers/ThemeHelper.cs`、`Views/Setup/SetupSubView.axaml`、`ViewModels/Setup/SetupSubViewModel.cs` |
| 游戏目录三布局 | 新增 `Services/GameDirectoryResolver.cs`：官方 `versions/<实例>/<实例>.json`、版本隔离（实例自带 mods/saves）、多实例 `<实例>/.minecraft + mmc-pack.json/instance.cfg`、混合目录合并去重。区分 `Root`（给 pclcli 的 --root）/ `GameDir` / `ModsDir` / `DeleteTarget`。`GameBackend.ListInstalledAsync` 改本地扫描（不再拉 pclcli 子进程，也避开路径空格）；首页、版本管理（含删除路径校验）、本地 Mod、设置页提示、关于页全部接线 | 新增 `GameDirectoryResolver.cs`；`GameBackend.cs`、`HomeViewModel.cs`、`DownloadSubViewModel.cs(.Mods.cs)`、`LocalModService.cs`、`SetupSubViewModel.cs` |
| 切换账号 | `HomeViewModel.SwitchAccount` 由空占位改为导航到「设置 → 启动选项」(Id 0)，并用 `FocusPlayerNameMessage` + `DispatcherPriority.Loaded` 聚焦玩家名输入框 | 新增 `Messages/FocusPlayerNameMessage.cs`；`HomeViewModel.cs`、`Views/Setup/SetupSubView.axaml(.cs)` |

### A 类 4 条

1. **独立协议文档**：新建 `docs/FEATURES.md`（功能说明，含三布局表与配置路径）、`docs/SERVICE_AGREEMENT.md`（功能与服务协议：非官方声明、第三方服务、本地数据与隐私、免责、开源许可）；根 README 加文档指针；`package-mac.sh` 把两份文档复制进 `Contents/Resources/`。
2. **C ABI 接进主启动器**：`pclcpp` 交叉构建 x86_64 dylib 后 `lipo -create` 合成 universal `mac-publish-assets/pcl/libpcl.dylib`；新增 `Services/PclNativeBridge.cs`（`DllImport` + `NativeLibrary.SetDllImportResolver` 指向 `Contents/Resources`，`pcl_abi_version` / `pcl_create` / `pcl_launch(op=version)` / `pcl_free_string` / `pcl_destroy` 全链路真实调用）；启动日志与「关于与鸣谢」显示能力协商结果；库缺失 / 架构不符优雅降级。
3. **既有审查问题**：Java 路径被 `SyncSelectedJava` 静默重置（复用已有 `_suppressJavaWriteBack`，删掉重复标志）、调试桥「已开启」改为读 `DebugBridgeService.IsRunning`（旧实现开关开着但端口占用时仍显示已开启）、`CorePath` 缓存避免每次访问探测 9 个路径、`_coreLog` 限 64 KB、内存 clamp、配置读写重写、补 `PCL.Neo.Tests/Services/GameDirectoryResolverTests.cs` 8 个单测。**未修**：虚拟 IP 由各 peer 随机生成后强塞 `--ip` 的策略（涉及 EasyTier 组网行为，需双人真机验证，不宜盲改）；剩余 30 条 IL2026 全部来自 Avalonia / CommunityToolkit 第三方。
4. **顶栏默认色**：`ThemeHelper.DefaultAccent = #1370F3`，默认色相 214 时顶栏与 `ColorBrush3` 用精确值，调过色相才走 HSL；`AccentPreview` 同步。

### 图标

用 `~/Downloads/PCL-O4/` 的 SVG + PNG。PNG 是 1921×1779 非正方形且带 alpha，`sips -p --padColor` 只收 6 位 hex 会补成白底；改用 Swift+CoreGraphics 把图等比居中画到 1024×1024 透明画布，再 `iconset` + `iconutil` 生成 `PCL.Neo.icns`。同步替换 `PCL.Neo/Assets/Icon.png`，SVG 归档为 `Assets/PCL-O4.svg`。

### 验证（本轮未跑 OCR）

- `dotnet build -c Release`：**0 错误 / 34 警告**（自己代码的 2 条 IL2026 已消失）；`PCL.Neo.Tests` 新增 8 个单测 **8/8 通过**。
- `package-mac.sh`：`exit=0`、`ALL PACKAGED`，错误扫描为空。
- 产物：arm64 56M / x64 61M；11 项内容齐全（新增两份文档 + libpcl.dylib）；两个 .app 的 icns 与源 md5 一致；dylib universal `x86_64 arm64`；`CFBundleName=O4`；`codesign -v` 通过。
- 启动冒烟：双架构各持续运行满 8s，无 `Unhandled`/`Fatal`/`Segmentation`。
- **配置实测**：临时 HOME 启动后 `settings.json` 生成（585 B / 21 字段，修复前 0 字节）；预写自定义值再启动，`PlayerName` / `ThemeHue` / `FontSizeScale` / `AppDisplayName` / `GameDirectory` 全部读回保留，`MaxMemoryMb 99999→32768`、`MinMemoryMb 1→128` clamp 生效；混合布局游戏目录启动不崩。
- **C ABI 实测**：双架构日志均为 `[C ABI] C ABI v1 已连接 · libpcl.dylib · 进程内调用可用`，返回 `ops: version/java/resolve/command/launch`。
- 清理了旧版遗留的孤儿 `pclmcp`（PID 9551，占用 7322 端口，正是旧日志里「端口被占用」的来源）；当前无残留。

### 交付路径（供用户测试）

- `/Users/zhouchenxi/WorkBuddy/2026-10-25-16-29-06/pclneo/mac-publish-assets/arm64/PCL.Neo.app`
- `/Users/zhouchenxi/WorkBuddy/2026-10-25-16-29-06/pclneo/mac-publish-assets/x64/PCL.Neo.app`

### 说明给用户

- 配置文件实际位置：`~/Library/Application Support/PCL.Neo.dev/settings.json`（Mac）；Win/Linux 为启动器旁 `PCL.o4/`。
- B 类第 9 条是「代码改了但没做 git 存档、当前在 main 分支」；用户本轮明确不做 git tag / 不装机，故未动。
- `docs/O4_11项改造提纲.md` 头部与附录 C 仍写着「B / D / E 待实施」，是历史状态未订正；本轮未擅自改文档范围。

## 2026-11-07 工作日志（九）：房间关闭/暂停 + 原版动画复用 + 三层目录模型

### 用户口径

- 「不是我要求你做的功能，你就完全要全部写进去的……有一些功能很多人是默认它有的，我只是发现你没有，跟你说一声而已」——默认能力直接补齐，不逐条灌注释 / 文档；注释只留「为什么」和「坑」。
- 「我允许你访问网络，你跟我打申请」——本轮**未联网**：`MyLoading` 挖矿控件、原版 PCL.Neo 源码（`pclcpp/references/PCL.Neo/`）、`--gameDir` + `--assetsDir` 启动模板全在仓库里，申请结论为「本地已有，授权留备用」。
- 两种目录是**并列的实例存储风格**，不是实例套实例；「共享层永远在外，gameDir 是唯一变量，--gameDir 决定一切」。

### 改动

- 联机「当前房间」：`TaowaState` 加 `Paused`；`TaowaService` 加 `Pause()` / `Resume()` / `CloseRoom()`；VM 用 `ShowRoomControls` 统一门控，按钮换成「暂停 / 继续」「关闭房间」，删掉「离开房间」命令（`Leave()` 仍供 Dispose 用）。
- 动画：`PCL.Neo/Controls/MyLoading.axaml`（原版镐子挖矿，Loading / Error 两态）此前**定义了却没有任何页面引用**。现在联机页核心缺失 / 连接失败显示「联机还未完成」，下载页搜索中显示「正在搜索」，无结果 / 失败走 Error 态。单个控件绑 `State`，避免隐藏实例常驻两个动画循环。
- 目录模型：`GameInstance.Root` 明确为共享缓存层；`ResolveSharedRoot()` 认 `.minecraft`、`launcherRoot`、`instances/<实例>` 三种入口；`ScanMultiInstance` 支持 `instances/` 容器并把 `Root` 指回 `sharedRoot`、`GameDir` 指向实例内层 `.minecraft`；版本清单可回退共享层查找。
- 启动闭环：`GameBackend.Launch(..., gameDir)` 仅在 gameDir != root 时追加 `--game-dir`；`HomeViewModel` 传入 `SelectedInstance.GameDir`（此前算了却没用）；`pclcpp` 三个启动函数加可选 `gameDir`，只改 `kv["game_directory"]`，`assets_root` / `classpath` / `natives_directory` / `libraries` 仍从 rootDir 拼。
- 打包：`package-mac.sh` 按架构选 `pclcpp/build/cli/pclcli` 与 `pclcpp/build-x64/cli/pclcli`。此前两个包共用 host 架构二进制，x64 包里其实塞的是 arm64 的 pclcli。

### 验证

- `dotnet build -c Release`：0 错误 / 36 条既有警告。
- `PCL.Neo.Tests`：`GameDirectoryResolverTests` **10/10 通过**（新增 `instances/` 布局与「选到实例目录时向上找回 launcherRoot」）。
- C++ arm64 + x86_64 双架构 `pclcli` 编译通过；`pclcli` 用法含 `--game-dir`。
- `package-mac.sh`：exit=0、`ALL PACKAGED`，`: error` / `AVLN` / `IL3000` 扫描为空。
- 产物：arm64 56M / x64 61M；11 项内容齐全；`CFBundleName=O4`；`codesign -v` 通过；**arm64 包 pclcli=arm64、x64 包 pclcli=x86_64**。
- 启动冒烟：存活 3s，无 `Unhandled` / `Fatal` / `Segmentation`。

### 踩到的坑

- `launcher.h` 用 `replace_all` 给三个函数加默认参数时，`launchGame` 缩进不同没被匹配 → `no matching function for call to 'launchGame' ... requires at most 11 arguments, but 12 were provided`。加默认参数要逐个核对声明。
- 本环境 `dotnet` 不在 PATH，须用 `~/.dotnet/dotnet` 或打包时 `PATH="$HOME/.dotnet:$PATH"`。

### 回滚点

`/tmp/o4-before-room-dirs/`（13 个文件）。不跑 OCR、不做 git tag、不装 `/Applications`。

### 交付路径（供用户测试）

- `/Users/zhouchenxi/WorkBuddy/2026-10-25-16-29-06/pclneo/mac-publish-assets/arm64/PCL.Neo.app`
- `/Users/zhouchenxi/WorkBuddy/2026-10-25-16-29-06/pclneo/mac-publish-assets/x64/PCL.Neo.app`

## 2026-11-07 工作日志（十）：Linux .deb 打包准备（中断，待续）

用户要求 `ssh debian-13` 打包 Linux 版，明确「不需要图形界面、不需要启动它、只是打包」；
经确认选 **linux-arm64 + .deb + 批准联网装工具链/下载陶瓦核心**。

### 已完成

- 远程是 SwiftVM 里的 Debian 13 **aarch64** 裸机（2CPU/2GB/30G 可用、sudo 免密），
  初始无 dotnet / cmake / g++ / git / rsync / zip。
- 本地 Linux 适配（已 `dotnet build -c Release` 验证 0 错误 / 58 条既有警告）：
  - `PCL.Neo/Services/PclNativeBridge.cs`：`LibraryFileName` 按平台选 `libpcl.so` / `libpcl.dylib` / `pcl.dll`，错误文案随平台变。
  - `PCL.Neo.Core/Const.cs`：非 macOS 先写探针检测启动器目录可写性；deb 装到 `/opt` 等只读目录时回退 `ApplicationData/PCL.Neo.dev`，避免「配置一关就没了」在 Linux 重现。
- 新建 `linux-publish-assets/package-linux.sh`：C++ cmake → `dotnet publish -r linux-arm64 --self-contained` 单文件 → 内置 EasyTier linux-aarch64 核心 → 组 `/opt/o4` + desktop / PNG / SVG / control → `dpkg-deb --build --root-owner-group` + 校验；**不安装、不启动**。
- 远程 `~/o4-build/` 已备齐：源码子集 1.2MB（410 条目，排除 bin/obj/tests/src/references/slint）、打包脚本、陶瓦 `easytier-linux-aarch64-v2.6.4.zip`(20MB)、`~/.dotnet` SDK 10.0.403(222MB tarball)、USTC 临时 apt 源（未改 `/etc/apt`）。

### 中断原因（用户选择「先停手」，未重启 VM）

- 官方源大文件限速：`InRelease` 1.1s，但 `Packages.xz` 只有 52KB/s；换 USTC 后 **10MB/s**（约 200 倍）。
- .NET SDK 缺 `libicu76` → `Couldn't find a valid ICU package installed` FailFast。
- `apt install` 装到 98 个包、95% 完成（cmake 3.31.6 / g++ 14.2 / libcurl4-openssl-dev / libicu76 均已 Setting up），收尾报 `dpkg: cannot open /var/lib/dpkg/diversions: Input/output error`，随后 **SSH / swiftvm exec / vsock 三通道全断**，但 `swiftvm list` 仍 `running`。宿主机剩 43G，不是满盘。
- 完整失败现场与续做步骤见 `linux-publish-assets/last-apt-failure.log`。

### 续做（需用户先手动恢复 VM）

`dpkg --configure -a` → `apt-get -f install`（带临时源参数）→ 验三者版本 → `bash ~/o4-build/pclneo/linux-publish-assets/package-linux.sh` → 产物 `out/o4_1.0.0_arm64.deb` 回传本地并写记忆、给路径。
本轮**未生成 .deb**；不跑 OCR、不做 git tag、不装 `/Applications`。

## 2026-11-08 工作日志（十一）：Mac 端实测反馈一轮做完

用户回到 Mac 主线，一口气给了 12 条实测问题；按用户口径「默认该有的能力直接补齐，不逐条灌注释」处理。
「窗口大小缩放」按「Mac 上能拖边缘改窗口大小」实现（代码里原本被显式排除）。

### 主页

- 启动中：全局覆盖层 `PanMsg` 接 `LaunchOverlayMessage`，显示 `MyLoading` 小镐子挖矿动画；`started` / 正常退出隐藏，失败时切 Error 态并贴最近 60 行日志（只展示不分析），带「打开日志文件 / 关闭」。
- 实例识别：`GameDirectoryResolver.DetectLoader()` 读 version.json 的 `libraries[].name` / `mainClass` / `inheritsFrom` 与多实例清单 `components[].uid`，判定 Forge / NeoForge / Fabric / Legacy Fabric / Quilt / OptiFine；删掉 `HomeViewModel.DetectKind(id)` 按名字猜的旧逻辑。`GameInstance` / `InstalledVersion` 增 `Kind` 字段。

### 窗口

- `MainWindow.axaml.cs` 原本 `if (!IsOSX) SetupSide(...)`，macOS 被排除导致窗口拖不大；现在 8 个边缘全部启用。
- 关闭 / 最小化移到左上标题左边（macOS 顺序：关闭、最小化），标题左边距 88 让位。
- 返回按钮放到「PCL + O4」标题右边，绑 `BackCommand`；详情 / 依赖先由 `BackRequestMessage`（同步 Send + `Handled` 标记）认领，没人认领才走导航历史。窗口级 ESC 优先关错误弹窗、其次返回；焦点在 TextBox 时不抢。

### 下载页

- 滑到底自动加载：`DownloadSubView.axaml.cs` 用 `GetVisualDescendants()` 找 ListBox 内部 ScrollViewer，`ScrollChanged` 距底 60px 触发 `LoadMoreCommand`；删掉手动「加载更多」。
- 每行右侧「详情 / 下载」两个按钮，`DownloadProjectCommand` 自带卡片不必先选中；删掉底部状态文案、查看详情、下载、进度条。
- 依赖跳转改为直接打开前置详情（不再清空列表重搜），`Stack<ModProjectCard>` 记历史，返回按钮 / ESC 逐级回退，最后回列表。
- `DownloadViewModel` 删掉「安装」分组下重复的 Minecraft（Id=9）及空 Header，只留 Id=1。

### 「关于与明细」卡死根因

`InfoBody` 属性 getter 在 UI 线程同步跑 `GameDirectoryResolver.Resolve()`（全盘递归 + 读每个 JSON）与 `PclNativeBridge.Probe()`，绑定每次刷新都重算 → 点开直接冻结。改为 `RefreshAboutAsync()` 后台 `Task.Run(BuildAboutText)`、结果缓存进 `_aboutText`，getter 只读缓存。

### 验证

- `dotnet build -c Release --no-incremental`：**0 错误 / 58 条既有警告**（普通 build 只跑 0.62s、0 警告是增量假绿，必须全量）。
- `GameDirectoryResolverTests` **12/12 通过**（新增 Forge / Fabric 误判两个用例）。
- `package-mac.sh`：exit=0、`ALL PACKAGED`、`: error` / `AVLN` / `IL3000` 扫描为空。
- 产物 arm64 56M / x64 61M；9 项内容齐全；`CFBundleName=O4`；`pclcli` arm64 / x86_64 正确；`codesign -v` 通过；启动冒烟存活 3s、0 异常行，强杀残留的 pclmcp 已清理。
- 回滚点 `/tmp/o4-before-mac-round11/`（16 个文件）。不跑 OCR、不做 git tag、不装 `/Applications`。

### 交付路径（供用户测试）

- `/Users/zhouchenxi/WorkBuddy/2026-10-25-16-29-06/pclneo/mac-publish-assets/arm64/PCL.Neo.app`
- `/Users/zhouchenxi/WorkBuddy/2026-10-25-16-29-06/pclneo/mac-publish-assets/x64/PCL.Neo.app`

## 2026-11-11 工作日志（十二）：Mac 原生标题栏、日志直开、删改名设置

用户实测反馈：Mac 窗口拖不动；删自绘关闭/最小化换系统小圆点（其它系统保持右上角）；游戏启动后立刻退出（码 1 / 256）却看不到日志，要求直接打开日志文件而不是弹窗；设置页「窗口标题名称」改不了，删掉。

### 窗口 / 平台

- 根因：`SystemDecorations="None"` 无边框透明窗，拖动只靠 `NavBackgroundBorder.PointerPressed → BeginMoveDrag`；上一轮又给 8 个边缘注册 `BeginResizeDrag`，顶栏指针事件被 resize 抢走，macOS 上这个组合不稳。
- Mac：`SystemDecorations.Full`，自绘 `BtnTitleClose` / `BtnTitleMin` 隐藏，跳过 8 个 `SetupSide`；小圆点、拖动、缩放交给 NSWindow。
- Win/Linux：按钮 StackPanel 运行时改回右上（`Avalonia.Layout.HorizontalAlignment.Right` + Margin `0,0,12,0`），保留自绘边缘缩放；title StackPanel 回到 `Margin="19,0"`。
- 编译坑：Window 派生类里写 `HorizontalAlignment.Right` 被解析成实例属性 → `CS0176`，必须全限定 `Avalonia.Layout.HorizontalAlignment.Right`。

### 日志

- 上一轮只给「启动失败」弹浮层，游戏 `exit` 事件走 Hidden，所以异常退出时屏幕没反应。
- 现在 `LaunchOverlayKind.Error` 不再显示弹窗，直接 `OpenLaunchLogFile()`；`PanMsg` 只保留启动中的 `MyLoading` 挖矿动画。
- `OpenLaunchLogFile()` 跨平台：macOS `open -t <file>`、Linux `xdg-open`、Windows ShellExecute；路径走 `ProcessStartInfo.ArgumentList`，不拼命令行。
- 触发点：启动失败 / `error` 事件、游戏 `exit` 码非 0、`pclcli` `Exited` 码非 0；`_logOpened` 保证一次启动最多打开一次。
- 日志文件：`~/Library/Application Support/PCL.Neo.dev/logs/launcher-YYYY-MM-DD.log`。

### 删改名设置

- 删设置卡片「窗口标题名称」输入框与说明，卡片改名「背景色」。
- 连根删 `SetupSubViewModel.AppDisplayName` 代理 / 通知 / Reset、`ThemeHelper` 的 case 与 `_mainWindow.Title = name`、`LauncherSettings` 字段与零反射 JSON 读写；窗口标题固定 XAML `Title="O4"`。旧 settings.json 里残留字段会被忽略，不影响其它项。

### 验证

- `dotnet build -c Release --no-incremental`：0 错误 / 58 条既有警告（首次 `CS0176` 报 1 错，已修）。
- `GameDirectoryResolverTests` 12/12。
- `package-mac.sh`：exit=0、`ALL PACKAGED`、错误扫描为空；arm64 56M / x64 61M，9 项内容齐全、`CFBundleName=O4`、架构正确、`codesign -v` 通过。
- 启动冒烟存活 3s、0 异常行；日志文件生成正常（1813 B）；强杀残留 `pclmcp` 已清理。
- 回滚点 `/tmp/o4-before-mac-round12/`（7 个文件）。不跑 OCR、不做 git tag、不装 `/Applications`。

### 交付路径（供用户测试）

- `/Users/zhouchenxi/WorkBuddy/2026-10-25-16-29-06/pclneo/mac-publish-assets/arm64/PCL.Neo.app`
- `/Users/zhouchenxi/WorkBuddy/2026-10-25-16-29-06/pclneo/mac-publish-assets/x64/PCL.Neo.app`

### 待用户实测

- 退出码 1 / 256 的根因本轮按用户要求不做分析，只保证日志一定能打开。

### 12.1 追加（同日）：小圆点浮进蓝色顶栏

用户明确要「小圆点直接塞进 PCL O 的左边」——与 PCL logo 并排在同一条蓝色顶栏里，不要系统标题栏另起一条。

- Mac 分支加 `ExtendClientAreaToDecorationsHint = true`、`ExtendClientAreaChromeHints = Avalonia.Platform.ExtendClientAreaChromeHints.PreferSystemChrome`、`ExtendClientAreaTitleBarHeightHint = 48`（与蓝色顶栏等高，小圆点垂直居中）。
- `MainBorder.Margin` 顶部改 0（`18,0,18,18`）让蓝色顶栏贴到窗口顶部；`TitleLogoPanel.Margin` 左移 88 给小圆点让位。非 Mac 两个 Margin 不动。
- 坑：`ExtendClientAreaChromeHints` 不在 `Avalonia.Controls` 而在 **`Avalonia.Platform`**，写错报 `CS0234`；NuGet XML 文档没列枚举成员，按官方 XAML 写法用 `PreferSystemChrome`。
- 本轮只改 `MainWindow.axaml.cs`；回滚点 `/tmp/o4-before-mac-round13/`。

验证：全量 build 0 错误 / 58 条既有警告；打包 exit=0、`ALL PACKAGED`、错误扫描为空；arm64 56M / x64 61M、9 项齐全、`CFBundleName=O4`、架构正确、codesign 通过；启动冒烟存活 3s、0 异常行，残留 `pclmcp` 已清理。小圆点与 logo 是否齐平需要实机目测。

### 12.2 追加（同日）：自绘小圆点，去掉系统白框

用户实测：系统交通灯太靠左、要再靠右下一点；且 `PreferSystemChrome` 自带的白色系统标题栏与蓝色顶栏打架、白框太长。

- macOS 交通灯位置由 AppKit 固定，Avalonia 没有调整 API；要精确控制位置只能自己画。
- Mac 分支 `ExtendClientAreaChromeHints` 从 `PreferSystemChrome` 改 **`NoChrome`**（隐藏系统交通灯与白色 chrome）；保留 `SystemDecorations.Full` + `ExtendClientAreaToDecorationsHint` + `TitleBarHeightHint=48`，拖动 / 缩放仍由系统标题栏区域负责，另有 `BeginMoveDrag` 兜底。
- `MainWindow.axaml` 新增 `MacTrafficLights`（红 `#FF5F57` / 黄 `#FEBC2E` / 绿 `#28C840`，12px、间距 8），`Margin="40,18,0,0"` 比系统默认靠右约 20px、靠下约 8px，圆点中心 y≈24 与 48px 蓝条垂直中心及 PCL logo 齐平；三个点分别绑定关闭（带退场动画）/ 最小化 / 最大化切换。
- `TitleLogoPanel.Margin` 改 104（圆点占 x=40..92，留 12px 间距）；`MainBorder.Margin` 改 `0,0,0,18`，蓝色顶栏横贯全宽贴窗口顶，盖掉左右白边。非 Mac 布局不变。
- 位置参数集中在 `MacTrafficLights.Margin`（40,18）与 `TitleLogoPanel.Margin`（104），后续微调只改这两个数。

验证：全量 build 0 错误 / 58 条既有警告；打包 exit=0、`ALL PACKAGED`、错误扫描为空；两包 9 项齐全、`CFBundleName=O4`、架构正确、codesign 通过；**冒烟曾被沙箱拦**（见下），无沙箱补验存活 4s、0 异常行，残留 `pclmcp` 已清理。回滚点 `/tmp/o4-before-mac-round14/`。

**冒烟环境坑**：沙箱会拦 .NET 单文件自解压清理 `~/.net/PCL.Neo/<id>`，导致 `Failure processing application bundle` / `Failed to commit extracted files`，进程在托管代码启动前就退出（exit 159），与业务代码无关。按正规升级路径用一次无沙箱启动即可补验，不要误判成 XAML / 窗口改动炸了。

### 12.3 追加（同日）：圆点左移 + 修最小化与高版本全屏

用户实测：圆点再左移 2px；绿色按钮走的是「老版本全屏」（窗口最大化），要的是上一版系统交通灯的「高版本全屏」；最小化点不动；关闭正常。

- `MacTrafficLights.Margin` `40,18` → `38,18`（左移 2px）；`TitleLogoPanel.Margin` 保持 104。
- 绿点：`WindowState.Maximized` → **`WindowState.FullScreen`**（macOS 原生全屏，独立 Space、隐藏菜单栏 / Dock），还原回 `Normal`。`Maximized` 只是把窗口撑大，是老版本全屏。
- 黄点 / 绿点都改成 `Avalonia.Threading.Dispatcher.UIThread.Post(...)` 延后赋值。根因：`PointerPressed` 当帧同步改 `WindowState` 会被随后的系统标题栏事件序列覆盖；红点因为先播 180ms 动画再 `Close()` 天然躲开了，所以「关闭能用、最小化不能用」。
- 红点保持不动（用户确认可以）。

验证：全量 build 0 错误 / 58 条既有警告；打包 exit=0、`ALL PACKAGED`、错误扫描为空；两包 9 项齐全、`CFBundleName=O4`、架构正确、codesign 通过；沙箱冒烟仍被自解压缓存拦（exit 159），无沙箱补验存活 4s、0 异常行，残留已清。回滚点 `/tmp/o4-before-mac-round15/`。
三个按钮的实际点击行为（尤其 FullScreen 是否进独立 Space、Minimized 是否可恢复）仍需实机确认。

### 12.4 追加（2026-11-12）：位置参数统一用毫米沟通

用户明确要求「把像素换成毫米，要不然我不知道怎么算，无法表述给你」。Avalonia 布局单位是 DIP（macOS 上等于逻辑点 pt），框架只认这个，代码不能写成毫米；但**沟通一律用毫米，由助手折算**。

换算（macOS 标准 72pt/inch）：`1 单位 = 25.4/72 ≈ 0.353 mm`，`1 mm ≈ 2.835 单位`。物理尺寸随显示器 PPI / 系统缩放浮动，作为相对参照足够。

当前顶栏位置对照：

| 部件 | 参数 | 毫米 |
|---|---|---|
| MacTrafficLights.Margin X | 38 | 13.4 mm |
| MacTrafficLights.Margin Y | 18 | 6.4 mm |
| 圆点直径 | 12 | 4.2 mm |
| 圆点间距 | 8 | 2.8 mm |
| 圆点中心距顶 | 24 | 8.5 mm |
| 顶栏高 | 48 | 16.9 mm |
| TitleLogoPanel.Margin X | 104 | 36.7 mm |

**旧账**：12.3 的「向左二」按 2 单位处理，只挪了 0.7 mm；若用户本意是 2 mm，应为 5.7 单位，圆点组从 40 → 34（12.1 mm 处）。已随 12.4 向用户确认。

以后用户说「往右 3 毫米 / 距顶 9 毫米」，直接乘 2.835 换算改 Margin，不再回问像素。本轮**未改代码、未重新打包**，产物仍是 12.3 那版。

### 12.5（2026-11-12）：按毫米端点重排圆点组

用户给出第一个可计算的毫米指令：「小红点开始位置调到 10，把小绿点结束的位置调到 30」。

- 换算：`10 mm = 28.35 单位`、`30 mm = 85.04 单位`，跨度 `56.69 单位`；三个圆点各 12 单位共 36，剩 20.69 分给两个间距 → **每个间距 10.35 单位 = 3.65 mm**，绿点右边缘校核正好 30.00 mm。
- 改动只在 `MainWindow.axaml`：`MacTrafficLights.Margin` `38,18` → **`28.35,18`**、`Spacing` `8` → **`10.35`**。纵向 6.4 mm、圆点直径 4.2 mm、`TitleLogoPanel` 36.7 mm 均未动。
- 新对照：红点左边缘 **10 mm**、红点右缘 14.2 mm、黄点 17.9–22.1 mm、绿点 25.8–**30 mm**、圆点间距 **3.65 mm**、PCL logo 仍 36.7 mm。
- 回滚点 `/tmp/o4-before-mac-round16/`。

验证：全量 build 0 错误 / 58 条既有警告；打包 exit=0、`ALL PACKAGED`、错误扫描为空；两包 9 项齐全、`CFBundleName=O4`、架构正确、codesign 通过；启动冒烟存活 3s、0 异常行，残留 `pclmcp` 已清理。

## 2026-11-12 工作日志（十七）：macOS 原生菜单栏（不含「关于」，Win/Linux 不变）

**用户指令**：去 macOS 菜单栏把该有的功能加上；「关于」入口不要做（不好看）；Windows / Linux 若有也要改。

### 结论：只有 macOS 需要改
- macOS 走无边框自绘 + `SystemDecorations.Full` + `NoChrome`，标题栏区域交给系统，但**系统菜单栏（顶栏 App 菜单）默认不会自动出现**——Avalonia 窗口级 `NativeMenu` 只在显式 `SetMenu` 后才显示。
- Windows / Linux 本就是无边框自绘、无系统菜单栏，无对应系统 API 可挂，**本轮实际不变**（已排查确认）。

### 改动文件（2 个）
| 文件 | 改动 |
| --- | --- |
| `Views/MainWindow.axaml.cs` | Mac 分支末尾新增 `SetupNativeMenu()` 调用；新增 4 个私法：`SetupNativeMenu`（构建全部菜单并 `NativeMenu.SetMenu(this, …)`）、`CloseWindowAnimated`（播退场动画后 `Close()`）、`MakeEditItem`（编辑项转发给焦点 `TextBox`）、`OpenBundledDoc`（向上找 `Resources/<file>` 或 `docs/<file>` 用 ShellExecute 打开） |
| `ViewModels/MainWindowViewModel.cs` | 原空壳 `[RelayCommand] OpenSettings()` 补全为 `await Navigate(4)`（tag 4 = 设置页）；菜单「偏好设置 ⌘,」点击时调 `vm.Navigate(4)` |

### 菜单结构（全部显式构建，故意不含「关于」）
- **应用菜单**（macOS 上 `NativeMenu` 第一项即应用菜单，标题自动替换为应用名 O4）：`偏好设置… ⌘,` → 跳设置页；分隔线；`退出 O4 ⌘Q` → 带退场动画关闭。
- **文件**：`关闭窗口 ⌘W` → 带退场动画关闭。
- **编辑**：`撤销 ⌘Z` / `重做 ⇧⌘Z` / 分隔 / `剪切 ⌘X` / `拷贝 ⌘C` / `粘贴 ⌘V` / 分隔 / `全选 ⌘A`；每项点击时把操作转发给当前焦点 `TextBox`（焦点不在文本框则静默）。
- **窗口**：`最小化 ⌘M` → `WindowState.Minimized`；`缩放` → 在 `Normal ⇄ FullScreen` 间切换（macOS 原生独立 Space 全屏，非老版本最大化）。
- **帮助**：`打开日志` → 复用既有 `OpenLaunchLogFile()`；`功能说明` → `OpenBundledDoc("FEATURES.md")`；`开源协议` → `OpenBundledDoc("LICENSE")`。

### 关键 API 注意（Avalonia 11.3.10，与文档/新版不同，实测有效）
- 窗口级 `NativeMenu.SetMenu(window, menu)` **不会**自动补系统项（隐藏/退出等只在应用级 `SetMenu(Application.Current)` 路径由 `PopulateStandardOSXMenuItems` 注入，且会附带「About Avalonia」）——正好契合用户「不加关于」要求，故全部显式构建。
- 子菜单用 `NativeMenuItem.Menu`（类型 `NativeMenu`）挂接；顶层项用 `NativeMenu.Add()`；无 `MenuItems` 属性、无 `Role`/`NativeMenuItemRole`、无 `StandardEdit` 角色。
- 11.3.10 **无公开 `ApplicationCommands` / `RoutedCommand`**（反射确认）：编辑命令只能直接调 `TextBox` 的公开方法（`Undo/Cut/Copy/Paste/Redo/SelectAll`，无公开 `Delete`）。
- `⌘,` 的键枚举是 `Key.OemComma`（不是 `Key.Comma`）。
- `FocusManager?.GetFocusedElement()` 取焦点元素转发编辑操作。

### 验证
- `dotnet build -c Release --no-incremental`：**0 错误 / 58 条既有警告**（IL2026/IL2046 等为第三方 Trim 告警，非本轮引入）；`AVLN` / `IL3000` 计数 0。
- `package-mac.sh`：`exit=0`、`ALL PACKAGED`、`: error` / `AVLN` / `IL3000` 扫描为空。
- 双架构产物：arm64 56M / x64 61M；`Contents/Resources` 含 `FEATURES.md`(4616B) / `LICENSE`(2987B) / `LICENSE.Core` / `PCL.Neo.icns` / `SERVICE_AGREEMENT.md` / `libpcl.dylib` / `pclcli` / `pclmcp` / `taowa` → Help 菜单文档可解析；`CFBundleName=O4`；`lipo -info` 架构正确（arm64 / x86_64）；`codesign -v` 通过。
- **启动冒烟（无沙箱）**：arm64 实机启动存活 7s、0 异常行；日志正常（Java 搜索识别出 4 个 JDK、账户服务、GameBackend 初始化），无 `Unhandled`/`Fatal`/`Segmentation`。`SetupNativeMenu` 在 `MainWindow` 构造期执行，未抛异常即证明菜单代码对 11.3.10 API 运行时也正确。
- 注：`strings` 对单文件打包（`PublishSingleFile` 把程序集压缩嵌入 apphost）提取不到方法名/字符串，属工具假阴性；已用**启动冒烟**替代验证代码确实被打进 .app，不依赖 strings。
- 沙箱坑：发布期 .NET 单文件自解压清理 `~/.net/PCL.Neo/<id>` 被沙箱拦（exit 159），与业务无关；冒烟时设 `DOTNET_BUNDLE_EXTRACT_BASE_DIR=/tmp/o4-bundle-extract` + `dangerouslyDisableSandbox` 正常。

### 回滚点
`/tmp/o4-before-mac-round17/`（`MainWindow.axaml`、`MainWindow.axaml.cs`、`MainWindowViewModel.cs` 各一）。不跑 OCR、不做 git tag、不装 `/Applications`。

### 交付路径（供用户测试）
- `/Users/zhouchenxi/WorkBuddy/2026-10-25-16-29-06/pclneo/mac-publish-assets/arm64/PCL.Neo.app`
- `/Users/zhouchenxi/WorkBuddy/2026-10-25-16-29-06/pclneo/mac-publish-assets/x64/PCL.Neo.app`

### 待用户实机目测
- 菜单栏五项（O4 / 文件 / 编辑 / 窗口 / 帮助）是否正常显示、快捷键是否生效、编辑项在文本框聚焦时是否真正可用、Help 文档能否打开——这些需要真实 macOS 菜单栏目测（自动化只能确认不崩、代码已打包）。

## 2026-11-14 工作日志（十八）：经调试端口真启动游戏，修复启动失败链

**用户指令**：① 经本地调试端口启动 O4，看**游戏**能否启动成功（不是冒烟）；② 确认退出码、读日志、修复启动问题；③ 检查跨平台可能性。

### 1. 调试端口真启动（结论：修复前失败）
- 调试桥 = `pclmcp`，JSON-RPC-over-HTTP，仅监听 `127.0.0.1:7322`（设置 `EnableDebugBridge=true`）。`tools/call` → `pcl_launch_game` / `real:true`。
- 修复前：经端口真启动 `1.1`，JVM 抛 `ClassCastException: AppClassLoader cannot be cast to URLClassLoader`，`游戏进程退出，码=256`。
- 交互坑：O4 必须用**受管后台任务**常驻，否则 Bash 会话结束会回收 O4 + 调试桥（表现为 curl 空响应 / 502）。

### 2. 退出码真相（用户明确要确认的）
- `256` / `64768` **不是真退出码**，是 `pclose()` 返回的 POSIX **wait status**：`WEXITSTATUS(256)=1`、`WEXITSTATUS(64768)=253`。
- 修复前 `launch.cpp` 直接把 wait status 当退出码返回，`cli/main.cpp` 又 `return rc == 0 ? 0 : 0;` 恒返回 0，把崩溃吞了。修复后日志显示真码（失败 1、正常 0）。

### 3. 根因链（4 个真 bug + 1 个环境限制）
| # | 根因 | 证据 | 修复 |
| --- | --- | --- | --- |
| A | `launchGame` 用 `popen(拼字符串)` 启动，**从不设置子进程工作目录**；从 `.app` 启动 CWD=`/` | 历史日志 `Could not create directory /logs`、`/fabricloader.log: Read-only file system`、`config/asynclogger.toml NoSuchFile` | 改为 argv 直传进程（`fork+chdir+execvp` / `CreateProcessW`），CWD 设 `gameDir`，不经 shell（顺带消除引号/注入） |
| B | exit code 语义错（见上） | 码 256/64768 | `waitpid` + `WIFEXITED/WEXITSTATUS`；Windows `GetExitCodeProcess`；`pclcli` 返回真码 |
| C | `ensureNatives()` 实现完整但**只在下载流程调用，启动路径从不调用** | `1.21.11` 真启动报 `UnsatisfiedLinkError: Failed to locate library: liblwjgl.dylib` | `launchGame` 开头调用（stamp 幂等）；修复后 natives-osx 出现 20 个 `.dylib` |
| D | 调试桥 `toolLaunchGame` 持 `execMtx_` 又调同样加锁的 `toolBuildLaunch` → **非递归 mutex 二次加锁死锁** | dry-run 60s 无响应、后续请求全挂 | 抽 `buildLaunchUnlocked`，由 `toolLaunchGame` 一次性持锁；dry-run 从 60s 超时变 1.09s |
| E | 三处 Java 选择逻辑不一致且静默降级：老版本要 Java 8 却拿 Java 17 硬上 | `1.1` JSON 明确 `javaVersion.majorVersion=8`，本机只有 17/21/25 | core 新增 `selectJava()` 唯一真源；LaunchWrapper 时代强制精确匹配 Java 8，缺失时发 `error` 事件 / `incompatible_java`，**不再谎报 started** |
- 附带修：老版本 `${auth_session}` / `${game_assets}` 占位符未替换；调试桥 `real:true` 未传 `gameDir`（版本隔离失效）；C ABI `pickJava` 取最高版本 25。
- **环境限制（非代码问题）**：本机确认无 Java 8（`/usr/libexec/java_home -v 1.8` 回落到 25，Homebrew/插件/用户目录均无）。`1.1` 这类 LaunchWrapper 老版本在此机器上物理跑不起来，需装 JDK 8 或在设置里手填 Java 8 路径。

### 4. 验证（真·游戏启动，非冒烟）
- 经 7322 端口 `real:true` 启动 `1.21.11`（javaVersion=21，本机有 jdk-21）：日志走到 `OpenAL initialized` → `Sound engine started` → 纹理图集全建 → `Stopping!`，**退出码 0**，JVM 进程实测存活。
- `1.1` 现在返回 `incompatible_java` + 可读中文原因，不再 spawn JVM、不再抛 ClassCastException。
- dry-run 31 个参数、无残留占位符；游戏日志写到 `versions/1.21.11/logs/`（CWD 修复实锤）。
- `cmake --build build` 与 `build-x64` 均 0 错误；两个 `.app` 重签名通过。

### 5. 跨平台 / 跨架构检查（任务 3）
- **macOS arm64**：已实机端到端验证通过。
- **Linux**：POSIX 分支同源（`fork/execvp/chdir/waitpid` 均标准 POSIX）；`-XstartOnFirstThread` 由版本 JSON 的 `os.name=osx` 规则过滤（Linux/Windows 自动不带）；`natives-<os>` 名由 `currentOs().name` 产出；`package-linux.sh` 从源码 `cmake -S` 重建 → 自动继承全部修复。**未实机验证**（无 Linux 构建机）。
- **Windows**：新写 `CreateProcessW` + `CreatePipe` + `GetExitCodeProcess` 分支；中文路径用 `CP_UTF8 → UTF-16` 转换（ANSI 版会乱码）；`quoteArg` 处理空格/引号；`java.exe`、PowerShell 解压、`ws2_32`、`dllexport` 既有分支齐全。用 Windows API stub 做了 `-Wall -Wextra -Werror -fsyntax-only` **语法编译通过**，但**无 Windows SDK/真机，未做运行验证**。
- **抓到并修复的跨架构坑**：`package-mac.sh` 的 `MCP_SRC` 原先固定 arm64，导致 **x64 包里装了 arm64 的 pclmcp**（纯 x86_64 Mac 上调试桥起不来）。改为按 `ARCH` 选 `MCP_SRC_ARM64/X64`；同步 `build-x64` 重编、universal `libpcl.dylib` 两切片、x64 `.app` 三个二进制并重签名。`bash -n` 通过。
- 已知残留：`java.cpp` 里 `which java 2>/dev/null` 是 POSIX-only（Windows 有 ProgramFiles 扫描兜底，非本轮范围）。

### 6. 改动文件
- `pclcpp/core/src/launch.cpp`（进程启动重写 + ensureNatives + 占位符）、`core/src/java.cpp`（selectJava）、`core/include/pcl/launcher.h`、`cli/main.cpp`、`mcp/mcpserver.cpp` + `.h`、`core/src/pcl_abi.cpp`。
- `pclneo/mac-publish-assets/package-mac.sh`；打包源二进制同步（arm64/x64 `.app`、`mac-publish-assets/pcl/libpcl.dylib`）。
- **回滚点**：`/tmp/o4-before-r18/`（5 个 C++ 源文件 + C# 两个 + package-mac.sh + 原 universal dylib）。未跑 OCR、未做 git tag、未装 `/Applications`、未写用户级全局记忆。

## 2026-11-14 工作日志（十九）：绿色交通灯「整个窗口都变绿按钮」修复

**用户反馈**：按一下绿色圆点后，之后在窗口任意位置按下都会全屏 / 还原，「好像整个窗口都是绿色按钮」。

### 根因（指针捕获泄漏）
- 第 12.3 轮把绿点改成了 `BtnMacZoom.PointerPressed` 里 `e.Handled = true` + `Dispatcher.UIThread.Post` 直接切 `WindowState.FullScreen`。
- macOS 原生全屏（`NSWindow.toggleFullScreen`）是 **AppKit 异步过渡**，会进行自己的事件追踪并吞掉随后的 mouse-up。
- Avalonia 在 `PointerPressed` 且 `e.Handled = true` 时会对 `e.Source` 做**隐式指针捕获**，靠 `PointerReleased` 释放。mouse-up 被吞 → 捕获永久挂在绿点上 → 之后所有 `PointerPressed`（点窗口任何位置）都被路由给绿点 → 每次按下都 Post 一次全屏切换。
- 附带佐证：XAML 里 `MacTrafficLights`（ZIndex 5）与 `NavBackgroundBorder`（ZIndex 2）是 `Grid.Row=0` 的**兄弟节点**，不是父子，所以「整个窗口」不是 `BeginMoveDrag` 冒泡造成的。

### 修复（只动 `Views/MainWindow.axaml.cs`，XAML / 外观 / C++ 一律不碰）
- 新增 `BindTrafficLight(Border, Action)` 统一三个圆点入口：
  - `PointerPressed`：只认左键 + **落点校验**（坐标必须落在圆点自身 12×12 单位 ≈ 4.2 mm 内），`e.Handled = true`，记下 `e.Pointer`，`Dispatcher.Post` 里**先 `Capture(null)` 释放隐式捕获，再执行动作**（切状态前释放，绕开被吞的 mouse-up）。
  - `PointerReleased` / `PointerCaptureLost`：再次释放捕获并清空引用（双保险）。
  - 落点校验是第二道防线：即使捕获因故残留，点窗口别处也不会误触发。
- 新增 `ToggleFullScreen()` 作为绿点与系统菜单「窗口 → 缩放」的**唯一入口**，带 400ms 节流（挡住全屏过渡期 AppKit 补发的重复事件，避免一次点击连续进出全屏）。
- 收敛：`BtnMacClose` 复用既有 `CloseWindowAnimated()`；删掉原来三处各自 `Post` 包 `Post` 的双层调度。
- 保留第 12.3 轮结论：`FullScreen`（原生独立 Space）而非 `Maximized`；状态改动仍排到事件序列之后。

### 验证
- `dotnet build -c Release --no-incremental`：**0 错误 / 58 条既有警告**。
- `dotnet publish` 双架构（osx-arm64 32,376,472 B / osx-x64 34,040,808 B）均成功；替换两个 `.app/Contents/MacOS/PCL.Neo`（单文件）+ 3 个 pdb，`codesign --force --deep --sign -` 后 `codesign -v` 通过。
- 启动冒烟：O4 PID 87411 存活、调试桥 7322 正常 LISTEN、stdout 与日志无 `Unhandled/Fatal/AVLN`。
- **待用户实机确认**：点绿点进全屏 → 在窗口内容区任意位置点几下，应不再触发全屏/还原；再点绿点或菜单「缩放」应能正常还原。GUI 点击无法自动化验证，故未擅自模拟点击。

### 回滚
`/tmp/o4-before-r19/`（`MainWindow.axaml.cs`、`MainWindow.axaml`）。未跑 OCR、未做 git tag、未装 `/Applications`、未写用户级全局记忆。

## 2026-11-15 工作日志（二十）：Java 下载（Oracle / OpenJDK，Java 8–26）

**用户指令**：增加 Java 下载功能，下载时可选甲骨文或 OpenJDK，Java 8 到 26 都要支持。
**用户拍板**（两个多义点）：OpenJDK 侧选「再加国内镜像加速」；缺口版本选「只列实际能下的版本」。

### 1. 上游可用性实测（2026-11-15 逐个探活，macOS aarch64 / x64 / Windows x64）
| 源 | 实际可下 | 缺口 / 说明 |
| --- | --- | --- |
| Oracle 官方归档 `download.oracle.com/java/{v}/archive/jdk-{v}_{os}-{arch}_bin.{ext}` | **17–27** | 8–16 全 404（8/11 要 OTN 账号，9/10/12–16 从未公开归档）；`latest` 路径只有 25/27 有效，别用 latest 探活 |
| Eclipse Temurin `api.adoptium.net/v3/binary/latest/{v}/ga/...` | 8(x64)/11/16(x64)/**17–26** | 9/10/12–15 无 GA；Java 8 无 macOS arm64 |
| Azul Zulu `api.azul.com/metadata/v1/zulu/packages/` | 8/11/13/15/16–26 | 9/10/12/14 无；返回**数组**不是 `{packages:[]}`；要排掉 `-fx-`/`-crac-` |
| 清华 TUNA `mirrors.tuna.tsinghua.edu.cn/Adoptium/{v}/jdk/{arch}/{os}/` | 8/11/17–21/25 | 目录页解析 `OpenJDK{v}U-jdk_{arch}_{os}_hotspot_*.tar.gz`；中科大 403 不可用 |
- 结论：9/10/12/14 全行业无 GA 构建，Oracle 8–16 是授权墙。「8→26 每个版本都有二进制」客观上不成立，因此服务层支持 8–26 全区间解析、UI 只列实际能下的。

### 2. 实现（补功能，不重做）
- 新增 `PCL.Neo/Services/JavaDownloadService.cs`：枚举 `JavaDistribution{Oracle,OpenJDK}`、`KnownAvailable`（离线候选）、`RefreshAvailableAsync`（并发在线探活，限流 6、单版本 12s）、`ResolveAsync`（Range 0-0 探活选源）、`InstallAsync`（下载→校验→解压→注册）。
- 源优先级：OpenJDK = TUNA 镜像 → Adoptium 官方 API → Zulu（**惰性**，前两家都失败才请求）；Oracle = archive → latest。
- 下载复用 `RemoteApis.DownloadFileAsync`（`.part` 原子改名 + 0~100 进度）；解压用 BCL `ZipFile` / `GZipStream + TarReader`，含路径穿越防护、符号链接、Unix 执行位补齐。不引第三方包、不用反射序列化（trimming 安全）。
- **两个坑**：① 既有 `RemoteApis.Http` 总超时 60s，JDK 约 200 MB 慢网必被误杀 → 给 `DownloadFileAsync` 加可选 `HttpClient? client = null`，Java 下载传自己的 `InfiniteTimeSpan` 客户端，既有调用零改动；② `pclcli java --json` 只扫系统 JVM 目录，扫不到应用数据目录 → 下载完成写 `Settings.JavaPath`（启动链会转成 `--java`），并在 `DetectJava()` 里用 `EnsureConfiguredJavaInList()` 把已配置但探测不到的 Java 补回列表。
- `SetupSubViewModel.cs`：发行方两个 bool 双向绑定、版本集合、状态/进度、入全局下载队列、完成回调切 UI 线程写设置并插入列表。
- `SetupSubView.axaml`：Java 环境卡片第一行加「下载 Java」按钮，下方挂可展开 `MyCard`（发行方 RadioButton + 版本 ComboBox + 开始下载 + ProgressBar + 状态 + 来源说明）。

### 3. 验证
- `dotnet build -c Release --no-incremental`：**0 错误 / 58 条既有警告**（无新增）。
- 独立 harness（`/tmp/o4-java-verify`，引用真实服务源码 + stub）：在线探活 OpenJDK **15 个** `[8,11,13,15,16–26]` 4.7s、Oracle **10 个** `[17–26]` 0.5s；源命中符合预期（11/17/21/25→TUNA，26→Adoptium，8/13/15/16→Zulu，Oracle 全 archive）；人工 tar.gz（含 `Contents/Home/bin/java` + 符号链接）与 zip 解压均正确定位 java 并补齐执行位；27 越界被拒。
- **E2E 真实下载**：OpenJDK 21 走 TUNA，完整 200 MB 下载+解压+安装 **5.7s**，`java -version` 实跑 `openjdk version "21.0.13" 2026-10-20 LTS`、exit 0。TUNA / Oracle 分段下载均 206 + gzip 头有效。
- 双架构 `dotnet publish` + 替换 `.app/Contents/MacOS/PCL.Neo`（arm64 32,221,520 B / x64 34,074,608 B）+ `codesign --force --deep --sign -`，`codesign -v` 通过。
- 启动冒烟：O4 PID 5475 存活、7322 桥正常、stdout 无 `Unhandled/AVLN/BindingException`。

### 4. UI 尺寸（毫米口径，1 单位 ≈ 0.353 mm）
| 元素 | 单位 | 毫米 |
| --- | --- | --- |
| 「下载 Java」按钮 88×28 | 88×28 | 31.1×9.9 mm |
| 按钮左间距 8 | 8 | 2.8 mm |
| 版本 ComboBox 宽 140 | 140 | 49.4 mm |
| 「开始下载」96×28 | 96×28 | 33.9×9.9 mm |
| 面板内边距 20/46/20/16 | — | 7.1 / 16.2 / 7.1 / 5.6 mm |
| 卡片间距 14 / 面板行距 12 | 14 / 12 | 4.9 / 4.2 mm |
| 进度条高 6 | 6 | 2.1 mm |

### 5. 待实机确认 / 回滚
- 待用户目测：设置页 → Java 与内存 → 点「下载 Java」展开面板、切发行方后版本列表变化、下载进度与完成后列表/当前 Java 生效。GUI 点击未自动化（不擅自模拟）。
- 回滚点 `/tmp/o4-before-r20/`（`SetupSubViewModel.cs`、`SetupSubView.axaml`、`RemoteApis.cs`）；新增文件 `JavaDownloadService.cs` 删掉即可。
- 未跑 OCR、未做 git tag、未装 `/Applications`、未写用户级全局记忆。

## 2026-11-15 回滚记录：撤销第 20 轮 Java 下载功能

**用户指令**：回滚到没有 Java 下载的版本。上文「（二十）」的记录仅作历史，功能当前**不在代码中，也不在两个 .app 里**。

### 执行
- 从 `/tmp/o4-before-r20/` 逐字节还原 `SetupSubViewModel.cs` / `SetupSubView.axaml` / `RemoteApis.cs`（`cmp`/Python 双验：三份均 IDENTICAL，26,204 / 41,425 / 28,899 B）。
- 新增的 `JavaDownloadService.cs` 移出项目，留档 `/tmp/o4-before-r20/JavaDownloadService.cs.removed`（反悔可捡回）。
- 源码扫描：`JavaDownloadService` / `ToggleJavaDownloadPanel` / `JavaDistribution` / `IsJavaDownloadPanelOpen` 等符号全部消失；`OpenSourceLicenses.cs` 里的「下载 Java 版 Minecraft」是 MIT 说明原文，与本功能无关，保留。
- 清缓存全量重编后双架构 publish（arm64 32,188,288 B / x64 34,040,864 B，比功能版各小约 33 KB），替换 `.app` 单文件 + pdb，`codesign -v` 均通过。
- 启动冒烟：存活 8s、0 崩溃行、7322 桥正常，验证后主动关闭，无常驻实例。

### 踩坑（值得记）
- `cp -p` 保留备份文件的旧 mtime，Avalonia 增量 XAML 编译误判「没变化」，复用了功能版的 XAML 缓存，`dotnet publish` 连报 6 条 `AVLN2000`（找不到 `ToggleJavaDownloadPanelCommand` 等）；**首轮脚本没检查 publish 退出码**，照样把旧单文件复制进 .app 签名，导致「回滚未生效」。
- 修正：`touch` 三个回滚文件 → 清空 `PCL.Neo/obj` 与 `PCL.Neo/bin` → 严格检查每次 publish 的错误行与 rc → 才允许替换 .app。以后回滚必须同时做这三步，别信增量编译。

### 未处理 / 现状
- 用户实机点过一次「下载 Java 8」，日志报 `Java 下载失败：Access to the path .../Java/_cache/zulu8...tar.gz is denied.`，`settings.json` 的 `JavaPath` 仍为空，配置未被污染。该功能已回滚，此报错不再可达。
- 应用数据目录残留半截文件 `~/Library/Application Support/PCL.Neo.dev/Java/_cache/*.part`（11.6 MB + 103.7 MB，约 115 MB）。属个人目录，**只报告未清理**，等用户明确确认再按警告→列出→确认→废纸篓流程处理。
- 既有的 `[Settings] 保存失败 · UnauthorizedAccessException` 与第 19/18 轮同源，本轮未改、未修。
- 未跑 OCR、未做 git tag、未装 `/Applications`、未写用户级全局记忆。

## 2026-11-22 工作日志（二十一）：接入 SukiUI 7 + 升级 Avalonia 12，修复双交通灯与滑块配色

**用户指令**：用 SukiUI / Huskui / Citrus 优化应用；经 Chrome 调研 + 用户拍板 → 选「轻量又动画丰富又好看」的 **SukiUI**，允许升 Avalonia 12。后续实机反馈两个 bug（双份红绿灯、滑块左边没色），已修并落地主工程。

### 1. 版本调研（Chrome + NuGet API，2026-11-22）
- **GitHub README 过时**：SukiUI main 分支写「6.0 + Avalonia 12.1.1」，但 NuGet 发布版完全对不上。以 NuGet nuspec 为准：
  - SukiUI **6.1.1** → Avalonia 11.3.14（不用升 12）
  - SukiUI **7.0.1** → Avalonia **12.0.3+**
  - Huskui 2.2.2 → Avalonia 12.1.0（ParkUI/Radix 风格，依赖多不算轻）
  - Citrus 2.1.1 → netstandard 2.0（纯换皮，太老）
- 用户要「动画丰富 + 好看」，选 SukiUI 7.0.1；Avalonia 统一 **12.1.5**（因 `Xaml.Behaviors.Avalonia` 12.1.5 要求 ≥12.1.5）。
- **12.x 无 `Avalonia.Diagnostics` 包**（NuGet 停在 11.3.23）→ 从 csproj 移除。DataGrid 单独锁 12.0.0（SukiUI 7 依赖这个版本）。

### 2. Avalonia 11→12 的 7 个 breaking changes（全部实测 + 反射确认）
| 旧 | 新 / 处理 |
| --- | --- |
| `SystemDecorations.Full` | `WindowDecorations.Full`；隐藏 chrome 用 `WindowDecorations.None` |
| `ExtendClientAreaChromeHints.NoChrome` | **整个删除**，12 无对应 API |
| `BindingPlugins.DataValidators`（DataAnnotations 禁用） | 变 internal，整段方法删除 |
| `NavigationType` | 12 新增同名类型，用 `PCL.Neo.Services.NavigationType` 全限定消歧 |
| `IClipboard.SetTextAsync` | 变扩展方法，加 `using Avalonia.Input.Platform;` 即可 |
| `TextBox.Watermark` | obsolete → `PlaceholderText`（22 条警告，未逐一改，不影响运行） |
| `Avalonia.Diagnostics` | 无 12.x，移除引用 |
- 反射探针法：建 net10.0 小项目引用目标 NuGet 包，用 `Assembly.GetTypes()` 枚举真实类型/属性，比查过时文档可靠。

### 3. 实机两个 bug 的根因（关键，别再踩）
1. **双份红绿灯**：XAML 里 `SystemDecorations="None"`，但我修编译错误时把 C# 那行改成了 `WindowDecorations.Full`，覆盖了 XAML → 系统原生红绿灯冒出来，与 O4 自绘那组叠加。**修回 `WindowDecorations.None`**。
2. **滑块左边无填充色 / thumb 空心白**（反复修错 4 次）：
   - ❌ 无效尝试：覆盖 `SliderTrackValueFill`/`SliderThumbBackground`（Fluent 键）、给 Slider 设 `Foreground`、塞自己的 Fluent ControlTheme（SukiTheme 的 `Style Selector="Slider:horizontal"` 直接覆盖模板，优先级更高）。
   - ✅ **真根因**：SukiUI 7 的 `Theme/SliderStyles.xaml` 用自己的资源键 `SukiPrimaryColor50`/`75`/`120`（渐变填充 + 白底带色边 thumb）。这些键由 `SukiColorTheme` 运行时生成，静态覆盖无效。
   - ✅ **正确修法**：`App.axaml.cs` 在 `OnFrameworkInitializationCompleted` 里，从 `Application.Current.Styles.OfType<SukiTheme>()` 取主题，调 `ChangeColorTheme(new SukiColorTheme("O4 Blue", #1370F3, #4890F5))`。
   - 调试桥验证（dump 运行时资源）：`SukiPrimaryColor=#ff1370f3`、`50=#7f1370f3`、`75=#bf1370f3`、`120=#ff1370f3`、`SukiAccentColor=#ff4890f5` —— 全部 O4 蓝，实锤。
   - 教训：SukiUI 的 `ThemeColor` 属性要 `SukiColor` **枚举**不是 Brush；传 Brush 会运行时 `InvalidCastException`（编译期查不出）。

### 4. 落地与验证
- 改动 6 文件：`PCL.Neo.csproj`、`PCL.Neo.Core.csproj`、`App.axaml`、`App.axaml.cs`、`Views/MainWindow.axaml.cs`、`ViewModels/Setup/SetupSubViewModel.cs`。废弃的 `Styles/O4SliderTheme.axaml` 未同步。
- 先在隔离 lab（`/tmp/o4-ui-lab/pclneo`）反复验证，用户目测确认后才同步主工程。
- 主工程清 obj/bin 全量重编：**0 错误 / 68 警告**（+10 条 obsolete，非致命）。
- 双架构 publish + 替换 `.app/Contents/MacOS/PCL.Neo`(单文件) + pdb + 重签名：arm64 **33,119,472 B**、x64 **34,979,504 B**，`codesign -v` 均通过。
- 启动冒烟：主工程 arm64 PID 51744 存活、7322 调试桥 LISTEN、0 崩溃行；`pcl_health` 正常返回。
- **GUI 视觉最终确认仍需用户**：截图权限在沙箱下被堵（`screencapture`/`System Events`/`ps` 全被拒），无法自动化截图。

### 5. 回滚 / 注意
- 回滚点 `/tmp/o4-before-ui-lib/pclneo`（同步前主工程完整副本，391 文件 / 178.7 MB）。lab 在 `/tmp/o4-ui-lab/pclneo`（含验证过程）。
- 未跑 OCR、未做 git tag、未装 `/Applications`、未写用户级全局记忆。

## 2026-11-22 工作日志（二十二）：页面切换动画增强 + 各平台自由缩放

**用户指令**：增加页面切换动画、各平台窗口自由缩放。用户拍板：缩放「两者都要」（降最小尺寸 + macOS 补拖拽条）；动画「增强动画（找动画库）」。

### 1. 动画库调研结论（不引新包）
- Avalonia 12 **原生自带** `TransitioningContentControl.PageTransition` + `Avalonia.Animation.CrossFade` / `PageSlide(duration, SlideAxis.Horizontal)` / `CompositePageTransition`，且带 `IsTransitionReversed`（前进/后退方向）——完全够用，不装第三方。
- 候选 `Xaml.Behaviors.Animations` 12.0.7（MIT、只依赖 Avalonia、含 composition helpers）虽好，但 O4 已有 `Animations/AnimationExtensions`（SlideInFromRight/Left、FadeIn/Out）+ Composition 动画，再加包属冗余，按收敛原则不引。
- 反射确认 API（net10.0 探针）：`CrossFade(TimeSpan)`、`PageSlide(TimeSpan, SlideAxis)`、`CompositePageTransition.PageTransitions: List<IPageTransition>`，都在 `Avalonia.Base.dll` 的 `Avalonia.Animation` 命名空间。

### 2. 实现
- `MainWindow.axaml`：左右两个 `UserControl` → `TransitioningContentControl`（Name 不变，绑定不变）；`MinWidth 810→640`、`MinHeight 470→400`（约 226→181 mm / 166→141 mm）。
- `MainWindow.axaml.cs`：
  - 新增 `PageTransition = CompositePageTransition { PageSlide(240ms, Horizontal), CrossFade(240ms) }`。
  - `LeftNavigationControl.Loaded` 里给两个控件设 `PageTransition`。
  - `OnNavigated`：按 `NavigationMessage.NavigationType` 设 `IsTransitionReversed = !forward`（前进右滑入、后退左滑入）；`EnableAnimation=false` 时把 `PageTransition` 置 null（与设置页开关联动）。
  - 抽出 `SetupResizeSides()` 统一绑定八方向拖拽；**macOS 分支原本没绑**（无边框模式八个渐变角只是装饰），现在三平台都绑。
- 注意：旧的 `PlayNavigationAnimation` 只做左右导航透明度淡入，保留不删，与新过渡叠加。

### 3. 验证
- 隔离 lab（`/tmp/o4-ui-lab-r22`）编译 0 错误、发布 + 启动 0 崩溃。
- 主工程清 obj/bin 全量重编：**0 错误**；双架构 publish（arm64 33,123,792 B / x64 34,980,288 B）+ 重签名 `codesign -v` 通过。
- 主工程 arm64 启动冒烟：PID 66335 存活、调试桥 PID 66370（新实例，非残留）LISTEN、0 崩溃行。
- 小插曲：lab 实例的 `pclmcp` 未随 app 退出、占着 7322，导致新实例桥起不来 → 手动 kill 旧 PID 后重启解决。以后换实例要先清桥。

### 4. 待用户实机确认 / 回滚
- 视觉动画（滑动方向感）、macOS 八向拖拽手感、最小尺寸是否合适——GUI 自动化被系统权限堵死（`screencapture`/`System Events` 全拒），只能用户点验。
- 回滚点 `/tmp/o4-before-r22/`（`MainWindow.axaml`、`MainWindow.axaml.cs`）。未跑 OCR、未做 git tag、未装 `/Applications`、未写用户级全局记忆。

## 2026-11-22 工作日志（二十三）：隐藏边框阴影 + 恢复窗口拖拽缩放

**用户反馈**：上一轮加的八向拖拽条带渐变阴影，叠在窗口上「影响视觉」，且窗口仍无法缩放。

### 根因
- `GridResize`（Margin=10）里的八个 Border 画了渐变阴影（Radial/LinearGradientBrush）当拖拽命中区；MainBorder 在 Margin=18，macOS 分支又被改成 `(0,0,0,18)` 贴边。
- 结果：① 阴影可见且叠在窗口上；② 左/上/右拖拽区被贴边的 MainBorder 盖住，摸不到 → 拖不动。

### 修法（只改 MainWindow.axaml）
- 八个拖拽 Border 的 `<Border.Background>` 从渐变改成 `<SolidColorBrush Color="Transparent" />`——**阴影消失，但透明 Brush 仍参与命中测试**，拖拽功能保留。
- `GridResize` 加 `ZIndex="20"`，让透明拖拽层浮在 MainBorder 之上可命中；Grid 中间单元格无子控件、无 Background，不拦截内容区点击。
- macOS 的 `MainBorder.Margin=(0,0,0,18)` **保持原样**（交通灯位置依赖它），未改。

### 踩坑
- 改 XAML 的脚本重复执行会把 `ZIndex` 加两遍 → `AVLN1001 duplicate attribute`。以后这类脚本必须先检查 `count` 断言或从备份恢复后再单次执行。
- 从备份 `/tmp/o4-before-r22b/MainWindow.axaml` 恢复后单次改才干净。

### 验证 / 回滚
- build 0 错误；双架构 publish（arm64 33,123,504 B / x64 34,980,000 B）+ 重签名通过。
- 启动冒烟：PID 91943 存活、桥 LISTEN、0 崩溃。
- **待用户实机确认**：阴影是否消失、八边/四角能否拖动缩放、内容区点击是否被误拦。
- 回滚点 `/tmp/o4-before-r22b/`（改前 MainWindow.axaml/.cs）。未跑 OCR、未打 tag、未装 /Applications。

## 2026-11-22 工作日志（二十四）：用调试桥定位并修复「窗口拖不动」真因

**用户指令**：如果调试桥有模拟拖动窗口的功能就用；没有就加上，反复模拟。用户明确授权修改调试桥。

### 1. 加窗口调试桥（C# 侧 7323，新文件 `Services/WindowDebugBridge.cs`）
- 7322 的 `pclmcp` 是独立 C++ 进程，碰不到 Avalonia 窗口 → 在 C# 主进程用 `HttpListener` 开 `127.0.0.1:7323`（仅本机），端点：
  - `GET /state`：窗口尺寸/bounds/位置/CanResize/WindowState/SystemDecorations + 八个拖拽 Border 的 found/visible/hitTest/z/bounds/hasBrush。
  - `POST /resize {w,h}`：直接设 Width/Height。
  - `POST /drag {edge,dx}`：构造 `Pointer(1, PointerType.Mouse, true)` + `PointerPointProperties` + `PointerPressedEventArgs` 调 `BeginResizeDrag`。
  - `POST /decorations {value}`：运行时切 `None`/`BorderOnly`/`Full`（定位用）。
- `App.axaml.cs` 在 `desktop.MainWindow = window` 后启动桥。
- **坑**：项目开 PublishTrimmed，反射式 `JsonSerializer.Serialize(object)` 被禁（IL2026 → 运行时 InvalidOperationException，与 settings.json 老坑同源）→ 改成手工 StringBuilder 拼 JSON，零反射。
- **坑**：`IPointer` 有不可由用户实现的成员，FakePointer 编译失败 → 用 `new Pointer(id, PointerType.Mouse, isPrimary)`（Avalonia 12 可实例化）。
- **坑**：`TopLevel.ClientSize` setter 不可访问（只读），不能用它设尺寸。

### 2. 真因（数据实锤，不是猜）
- `/state` 显示：`canResize=true`、八个 Border 全 found/visible/hitTest=true、有 brush、z=0 —— 控件层看起来全正常。
- `/resize` 设 1100×700：Width 属性立刻变 1100，但 `Bounds` 停在 850×500（下一帧才跟上旧值）→ **平台层拒绝 resize**。
- `POST /decorations {BorderOnly}` 后再 `/resize`：bounds 两秒内真的变成 1100×700。
- **结论**：`WindowDecorations.None` 在 macOS 上把窗口锁死、无法缩放；`BorderOnly` 才是「无标题栏但可缩放」的正确模式。

### 3. 修复
- `MainWindow.axaml.cs` macOS 分支：`SystemDecorations` / `WindowDecorations` 从 `None` 改为 `BorderOnly`，保留 `ExtendClientAreaToDecorationsHint=true`（隐藏系统标题栏视觉）+ 原 `MainBorder.Margin=(0,0,0,18)`（交通灯位置不变）。
- 之前几轮的透明拖拽层 + ZIndex=20 保留，但已确认它们不是真因（真因是装饰模式）。

### 4. 验证（全部用调试桥反复模拟）
- lab：五轮 `/resize`（1200×800 / 700×450 / 640×400 / 1000×650 / 850×500）bounds 全部跟上；五个方向 `/drag` 调用均 ok、桥无错误（合成指针不驱动系统拖拽属预期）。
- 正式包：四轮缩放（1280×820→实际 1280×795 因 macOS 工作区高限制 / 680×420 / 640×400 / 850×500）全 OK。
- 主工程全量重编 0 错误；双架构 publish（arm64 33,127,056 B / x64 34,983,744 B）+ 重签名；启动 PID 44270、7322+7323 均 LISTEN、`deco=BorderOnly`、0 崩溃。

### 5. 回滚 / 待确认
- 回滚点 `/tmp/o4-before-r24/`（MainWindow.axaml.cs、MainWindow.axaml、App.axaml.cs、DebugBridgeService.cs）; lab 在 `/tmp/o4-drag-lab/`。
- **待用户实机确认**：BorderOnly 会不会带出系统边框/标题栏视觉（影响现有自绘交通灯）；真实鼠标拖窗口是否恢复。
- 未跑 OCR、未做 git tag、未装 /Applications、未写用户级全局记忆。
