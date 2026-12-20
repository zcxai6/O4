Review complete: 34 finding(s) across 6 selected item(s).

─── PCL.Neo/ViewModels/Home/HomeViewModel.cs:117-118 ───
[bug · high] `Dispose()` is called by `NavigationService.NavigateToAsync` whenever the main VM
changes (line 176), not only when the launcher exits. Disposing `_gameProcess` while the game is
still running releases the process handle, so the `proc.Exited` handler registered in `LaunchAsync`
no longer fires: if the game was launched with `BackgroundLaunch`, the hidden main window is never
restored when the game quits. It also makes `ExitCodeOf` throw internally (`-1`). Additionally,
because `IsLaunching`/`_gameProcess` are per-VM state, navigating to another page and back creates a
fresh `HomeViewModel` with `IsLaunching == false`, so the user can launch a second game instance
while one is running. Recommend tracking the game process in a singleton service instead of
disposing it here.

-         _gameProcess?.Dispose();
+         // 正在运行的游戏进程不能释放句柄：Exited 事件会失效，
+         // 「后台启动」隐藏的主窗口将永远不会被恢复。
          _gameProcess = null;


─── PCL.Neo/ViewModels/Home/HomeViewModel.cs:342-345 ───
[bug · medium] After the 20-second `Task.WhenAny` timeout the method returns while `result.Task` is
still pending and nobody observes it anymore. When a late `error` event arrives, `HandleLaunchEvent`
only logs it, so `Status` stays frozen at "正在启动…" and the real failure reason is never shown (the
subsequent `Exited` handler only resets `IsLaunching`). Set the failure state here directly so it
surfaces even when `LaunchAsync` has already returned.

                  case "error":
                      var msg = doc.RootElement.TryGetProperty("message", out var m) ? m.GetString() : "未知错误";
                      _log.Error($"启动器报错：{msg}");
+                     // 20 秒超时后 LaunchAsync 已返回，没人再 await result.Task，
+                     // 这里必须自己把失败状态落到 UI 上。
+                     Status = "启动失败：" + msg;
+                     IsLaunching = false;
                      result.TrySetResult(msg);


─── PCL.Neo/ViewModels/Home/HomeViewModel.cs:249-250 ───
[security · medium] `PlayerName` and `GameDirectory` come straight from user settings, but
`GameBackend.Launch` concatenates them into a single `ProcessStartInfo.Arguments` string
(`--username "{username}" --root "{root}"`). A user-editable player name (the settings page only
trims it) or a path containing a double quote breaks the command line and can inject extra
launcher/JVM arguments. Validate/reject quote characters here before calling `Launch`, or switch
`GameBackend` to `ProcessStartInfo.ArgumentList` (arguments are then escaped correctly).



─── PCL.Neo/ViewModels/Home/HomeViewModel.cs:267-268 ───
[bug · medium] `RestoreMainWindow()` runs on every process exit when `BackgroundLaunch` is enabled,
even if the window was never hidden (e.g. launch failed before the `started` event). It then forces
`WindowState = Normal` — un-maximizing the user's launcher — and calls `Activate()`, stealing focus.
Track whether the window was actually hidden before restoring it, and don't reset `WindowState`.

                  IsLaunching = false;
-                 if (BackgroundLaunch) RestoreMainWindow();
+                 if (_mainWindowHidden)
+                 {
+                     _mainWindowHidden = false;
+                     RestoreMainWindow();
+                 }


─── PCL.Neo/Services/LauncherSettings.cs:47-47 ───
[security · medium] The debug bridge is enabled by default, and `DebugBridgeService.Start()`
launches `pclmcp` listening on `127.0.0.1:7322` with CORS `*` and no authentication. Any local
process — or a web page issuing cross-origin requests to localhost — can therefore drive the bridge
out of the box. Prefer defaulting this off and letting the user explicitly opt in via the settings
page.

-     [ObservableProperty] private bool _enableDebugBridge = true;
+     [ObservableProperty] private bool _enableDebugBridge;


─── PCL.Neo/Services/LauncherSettings.cs:24-27 ───
[bug · medium] On Linux `SpecialFolder.ApplicationData` resolves to `~/.config`, so this computes
`~/.config/.minecraft`, while the official launcher uses `~/.minecraft`. A fresh Linux install will
therefore open on an empty instance list even though versions are installed. Branch on the OS like
`ConfigDirectory` does and use the home directory for Linux.

-     public static string DefaultGameDirectory { get; } = OperatingSystem.IsMacOS()
-         ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
-             "Library", "Application Support", "minecraft")
-         : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft");
+     public static string DefaultGameDirectory { get; } = Path.Combine(
+         Environment.GetFolderPath(OperatingSystem.IsWindows()
+             ? Environment.SpecialFolder.ApplicationData
+             : Environment.SpecialFolder.UserProfile),
+         OperatingSystem.IsMacOS() ? "Library/Application Support/minecraft" : ".minecraft");


─── PCL.Neo/Services/LauncherSettings.cs:65-66 ───
[bug · medium] The debounced save has two reliability gaps: (1) the timer is never disposed and no
final `Save()` is hooked into application shutdown, so any change made in the last 400 ms before
exit is silently lost (`App.axaml.cs` has no shutdown handler); (2) `Timer.Dispose()` does not
cancel an already-running callback, so an in-flight `Save()` can run concurrently with a newly
scheduled one — two unsynchronized `File.WriteAllText` calls on the same path can throw or leave a
truncated JSON file, which the next `Load()` silently replaces with defaults. Add a lock, write to a
temp file and move it into place, and flush on shutdown.



─── PCL.Neo/Services/LauncherSettings.cs:78-79 ───
[bug · medium] Loaded memory values are used verbatim. A hand-edited or corrupted `settings.json`
with `MaxMemoryMb = 0` / a negative value goes straight into `pclcli launch --memory` (and the log
line), producing a failed launch with a confusing message; `MinMemoryMb > MaxMemoryMb` is also
possible. Clamp both values on load (e.g. 512–65536 MB) and enforce min <= max.

-             MaxMemoryMb = data.MaxMemoryMb;
-             MinMemoryMb = data.MinMemoryMb;
+             MaxMemoryMb = Math.Clamp(data.MaxMemoryMb, 512, 65536);
+             MinMemoryMb = Math.Clamp(data.MinMemoryMb, 0, MaxMemoryMb);


─── PCL.Neo/ViewModels/Setup/SetupSubViewModel.cs:321-323 ───
[bug · critical] Java 路径会被静默清空（用户设置丢失）。`OnSelectedJavaChanged` 只要 `value == null` 就无条件写回
`Settings.JavaPath = ""`，而 `SyncSelectedJava()` 在「探测结果为空」或「路径不是 Ordinal 完全相等」（Windows
下盘符/大小写不同即不相等）时会把 `SelectedJava` 置为 null，于是探测一次就把用户保存的自定义 Java 路径抹掉了；`Settings.JavaPath` 又被
HomeViewModel / OnlineSubViewModel 的启动逻辑读取，抹掉后启动会悄悄退回自动选择。另外 `Javas.Clear()` 会让 ListBox 的
SelectedItem 变成 null（SelectedItem 默认双向绑定），同样会触发这条写回。字段 `_suppressJavaWriteBack`
显然就是为这个场景准备的，但全文件从未使用（编译期 CS0414/CS0169 警告）。

建议在程序化同步时置位抑制标志（并在 `SyncSelectedJava` 的 try/finally 中复位），且只在用户主动点选时才写回，避免用 null 覆盖已有路径。

+         // 程序化同步（探测完成 / 设置变更回灌）不写回，避免清空已保存的 Java 路径
+         if (_suppressJavaWriteBack) return;
+ 
          var path = value?.Executable ?? "";
          if (path == Settings.JavaPath) return;
          Settings.JavaPath = path;


─── PCL.Neo/ViewModels/Setup/SetupSubViewModel.cs:259-262 ───
[bug · medium] 这里的自动探测绕过了 `DetectJavaCommand` 的并发保护（`AsyncRelayCommand` 默认在执行期间
CanExecute=false，但直接调用方法不会置 IsRunning）。在第一次探测尚未返回时切到别的面板再切回「Java 与内存」，`Javas.Count == 0`
仍成立，会并发启动第二个探测：两个任务先后 `Javas.Clear()` / `Add`，导致列表重复或丢失、`JavaStatus` 与实际结果不一致。另外当本机确实没有 Java
时列表恒为空，每次回到该面板都会重新完整探测一次。

`_javaDetecting` 字段的注释写明就是为了防这个，但全文件没有对它赋值或判断，属于死代码。建议真正用起来（并在探测前判断、探测结束的 finally 中复位）。

      partial void OnPanelChanged(int value)
      {
-         if (value == 9 && Javas.Count == 0) _ = DetectJava();
+         if (value == 9 && Javas.Count == 0 && !_javaDetecting) _ = DetectJava();
      }


─── PCL.Neo/ViewModels/Setup/SetupSubViewModel.cs:256-257 ───
[bug · medium] `PCL.Neo.csproj` 里配置了 `<PublishSingleFile>true</PublishSingleFile>`（且
`PublishTrimmed=true`），单文件发布时 `Assembly.Location` 返回空字符串，`File.GetLastWriteTime("")` 会抛
`ArgumentException`。这个 getter 由「检查更新」面板的 `InfoBody` 绑定调用，异常发生在属性取值期间，用户看到的是绑定错误而不是这段说明文字。建议先判空再取时间。

-         $"构建时间：{File.GetLastWriteTime(typeof(SetupSubViewModel).Assembly.Location):yyyy-MM-dd HH:mm}\n" +
+         $"构建时间：{BuildTimeText}\n" +
          $"运行环境：{RuntimeInfo}";
+ 
+     /// <summary>单文件发布时 Assembly.Location 为空，GetLastWriteTime 会抛 ArgumentException。</summary>
+     private static string BuildTimeText
+     {
+         get
+         {
+             var location = typeof(SetupSubViewModel).Assembly.Location;
+             return string.IsNullOrEmpty(location) || !File.Exists(location)
+                 ? "未知（单文件发布不保留程序集路径）"
+                 : File.GetLastWriteTime(location).ToString("yyyy-MM-dd HH:mm");
+         }
+     }


─── PCL.Neo/ViewModels/Setup/SetupSubViewModel.cs:173-181 ───
[bug · medium] `GameDirectory` 没有做空值/空白校验，`Value` 会原样写进单例设置。用户在文本框里清空内容时，`Settings.GameDirectory` 变成
`""`，随后被 HomeViewModel 的 `ListInstalledAsync("")`、DownloadSubViewModel 的各处
`Path.Combine(_settings.GameDirectory, ...)` 以及 DebugBridgeService 的 `--root ""`
直接使用，产生一次无意义的失败扫描和错误日志（`LauncherSettings.Load` 只在下次启动时兜底成默认目录）。另外 TextBox 默认逐字符更新源，每敲一个字符都会触发
HomeViewModel 重新 `pclcli installed` 扫描；而 `Settings.GameDirectory` 的 setter 本身相同值不会通知，这里又无条件
`OnPropertyChanged()`，属于多余通知。建议忽略空白输入、仅在值变化时通知。

      public string GameDirectory
      {
          get => Settings.GameDirectory;
          set
          {
-             Settings.GameDirectory = value;
+             // 清空输入不应把空路径落盘（下游会拿它拼 --root / 扫描目录）
+             if (string.IsNullOrWhiteSpace(value)) return;
+             var v = value.Trim();
+             if (v == Settings.GameDirectory) return;
+             Settings.GameDirectory = v;
              OnPropertyChanged();
          }
      }


─── PCL.Neo/ViewModels/Setup/SetupSubViewModel.cs:135-135 ───
[bug · low] `BackgroundDownloadStatus` 是纯计算属性，只在会话切换（`OnSessionChanged`）和 `ClearFinishedDownloads`
时被重新通知，没有订阅 `_downloads.Items` 的 `CollectionChanged` / 每条任务的
`PropertyChanged`。后台任务真正开始、结束、失败时（`DownloadManager.RunAsync` 改
`State`）这个面板上的计数不会更新，用户看到的是过期状态。`ServiceStatusText` 同理没订阅 `TaowaService.Changed`（OnlineSubViewModel
已在用该事件）。建议在构造函数里订阅、在 `Dispose` 里解绑。



─── PCL.Neo/ViewModels/Setup/SetupSubViewModel.cs:189-189 ───
[bug · low] 每次击键都把空白输入重写成 `"Player"` 并立刻 `OnPropertyChanged()`，用户无法清空输入框（删到空时文本会瞬间跳回
`Player`，光标位置也被重置）。同样的逐字符写回还会让 `_onSettingsChanged` 在任意设置变更时重新通知
`PlayerName`，编辑过程中可能被打断。建议只在失焦/提交时做规范化，setter 中保留用户正在输入的原始文本（空值在落盘/启动前再兜底）。



─── PCL.Neo/ViewModels/Setup/SetupViewModel.cs:19-20 ───
[maintainability · low] 面板 id 是散落的魔法数字：这里定义 0/9/1/11/12/13/4/8/6/5，`SetupSubViewModel` 里再用同样的数字做
`Panel ==` 判断和 `HeaderText` / `InfoBody` 的 switch，`int.MinValue`
作为分组哨兵。两处一旦不同步（新增一个导航项忘了加分支），界面会静默退化到「设置 / 该设置项尚未接入」，不会有任何编译或运行时提示。建议抽成共享的 enum 或常量（例如
`SetupPanel`），两侧统一引用。



─── PCL.Neo/ViewModels/Online/OnlineSubViewModel.cs:455-458 ───
[bug · medium] Bracketed IPv6 keeps the brackets in the returned host (`[::1]`). `ServerPingService`
resolves the host via `TcpClient.BeginConnect(host, port)` / `Dns.GetHostAddresses`, which rejects
the bracketed literal, so pinging `[::1]:25565` always ends as Offline; the same wrong string is
forwarded to the game through `--server "[::1]"`. The direct-connect panel explicitly advertises
`[::1]:25565` support, so this path should strip the brackets. Related: when a colon exists but the
port fails to parse (e.g. `mc.example.com:abc`), the method falls through and returns the whole
address including the colon as host, which is also an invalid host.

-         if (address.StartsWith("[") && address.Contains("]:"))
+         if (address.StartsWith("[") && address.Contains(']'))
          {
-             var idx = address.LastIndexOf("]:");
-             var host = address[..(idx + 1)];
+             var end = address.IndexOf(']');
+             var host = address[1..end];
+             var portStr = address[(end + 1)..].TrimStart(':');
+             return (host, int.TryParse(portStr, out var p) && p is > 0 and <= 65535 ? p : 25565);
+         }


─── PCL.Neo/ViewModels/Online/OnlineSubViewModel.cs:114-115 ───
[bug · medium] `Dispose` releases the session/Taowa subscriptions but never disposes `_gameProcess`,
so every visit that joined a game leaks a `Process` handle plus the captured VM in the `Exited`
closure. `HomeViewModel.Dispose` (the established pattern in this codebase) does
`_gameProcess?.Dispose(); _gameProcess = null;` — worth mirroring here.

          if (!_settings.TaowaKeepAlive) _taowa.Leave();
+         _gameProcess?.Dispose();
+         _gameProcess = null;
          IsActive = false;


─── PCL.Neo/ViewModels/Online/OnlineSubViewModel.cs:420-420 ───
[performance · low] `GameBackend.Launch` forwards every non-JSON stdout/stderr line as `"LOG " +
line`, so the vast majority of invocations of this handler are plain log lines. Parsing each one as
JSON throws a `JsonException` (parse + exception allocation) and then lands in the `catch` block
only to log it. A game start emits hundreds/thousands of such lines, so it is worth short-circuiting
the `LOG ` prefix before parsing.

+             if (ev.StartsWith("LOG ", System.StringComparison.Ordinal))
+             {
+                 _log.Info(ev[4..]);
+                 return;
+             }
+ 
              using var doc = System.Text.Json.JsonDocument.Parse(ev);


─── PCL.Neo/ViewModels/Online/OnlineSubViewModel.cs:279-279 ───
[bug · low] On a failed ping `LatencyMs` is reset but `LatencyText` keeps the value from the
previous successful ping, so the row shows "无法连接：…" next to a stale "延迟 42ms". `PingDirectAsync`
resets `DirectLatencyText` in the same branch — this path should be consistent.

                  entry.LatencyMs = -1;
+                 entry.LatencyText = "延迟 --";


─── PCL.Neo/ViewModels/Online/OnlineSubViewModel.cs:200-200 ───
[bug · low] `AddServer` stores the address text verbatim while the direct-connect panel goes through
`ParseAddress`. Pasting the very common `mc.example.com:25565` into the address box therefore
creates an entry whose `Host` contains a colon: ping fails (BeginConnect) and `JoinServerAsync`
passes the malformed host to `--server`. Also `port <= 0` is the only validation, so values above
65535 are accepted and persisted. Parsing the input with `ParseAddress` (and validating `port is > 0
and <= 65535`) would make both entry paths consistent.



─── PCL.Neo/ViewModels/Online/OnlineSubViewModel.cs:85-85 ───
[bug · low] This fire-and-forget call shares the single `IsLoading` flag across overlapping runs. If
the user switches tabs while a load is still in flight, the first `finally` sets `IsLoading = false`
while the newer load is still running (the overlay disappears early), and the stale operation still
writes results/status for a tab that is no longer shown (e.g. `LanStatus`). There is also no
cancellation, so rapid switching re-triggers `RefreshServersAsync` pings for no benefit. A
generation counter or `CancellationTokenSource` per tab switch would make the loading state and
results reliable.



─── PCL.Neo/ViewModels/Online/OnlineViewModel.cs:38-39 ───
[maintainability · low] The constructor unconditionally resets the shared `OnlineSession.Tab` to 1.
Because `OnlineViewModel` is registered `Transient` and gets recreated on every navigation to the
Online page, the selection can never be remembered: leaving "直接连接" and coming back always lands on
"局域网世界" and re-triggers the 3 s LAN scan. It also raises `TabChanged` before `OnlineSubViewModel`
subscribes, so the only consumer that could observe it does not. Initializing the nav selection from
the session value (and letting the session keep it) would make the shared state meaningful.

          _session = session;
-         _session.Tab = 1;
+         foreach (var i in Items) i.IsSelected = i.Id == _session.Tab;


─── PCL.Neo/ViewModels/Online/OnlineSubViewModel.cs:120-122 ───
[bug · medium] `TaowaIsNotConfigured` / `TaowaIsConnected` are only refreshed from
`OnTaowaStateChanged`, but the generated `ObservableProperty` setter skips the changed hook when the
value is unchanged. `_taowaState` is explicitly initialized to `NotConfigured`, so on the very first
`SyncTaowa()` (state == NotConfigured, which is the normal "core missing" case) the setter is a
no-op and `TaowaIsNotConfigured` stays `false` — the "未配置" state can never be shown. Assign the
derived flags from the service state directly instead of relying on the change hook.

      private void SyncTaowa()
      {
          TaowaState = _taowa.State;
+         // 直接赋派生标志：字段初始值就是 NotConfigured，setter 在值相同时不会触发
+         // OnTaowaStateChanged，导致 TaowaIsNotConfigured 永远为 false。
+         TaowaIsConnected = _taowa.State == TaowaState.Connected;
+         TaowaIsNotConfigured = _taowa.State == TaowaState.NotConfigured;


─── PCL.Neo/ViewModels/Online/OnlineSubViewModel.cs:139-140 ───
[bug · medium] `LeaveRoomCommand` is never bound anywhere (OnlineSubView.axaml only binds
`CreateRoomCommand` / `JoinRoomCommand`), so there is no UI path to call `_taowa.Leave()`. Combined
with `TaowaKeepAlive` defaulting to `true`, `Dispose()` deliberately keeps the EasyTier core process
alive and the user has no way to stop it short of quitting the launcher — which contradicts the
stated "only stop when the user clicks 离开房间" contract. Either add a "离开房间" button bound to
`LeaveRoomCommand` (visible when connected) or don't keep the core alive by default.



─── PCL.Neo/ViewModels/Online/OnlineSubViewModel.cs:463-469 ───
[bug · low] A bare IPv6 literal (no brackets), e.g. `::1` or `2001:db8::1`, also reaches this
branch: `LastIndexOf(':')` splits the address into host `:` / `2001:db8:` with port `1`, so the
ping/join is sent to a bogus host. Since IPv6 is advertised in the UI hint, only split when there is
exactly one colon (host:port form), and treat multi-colon inputs as a bare IPv6 host.

-         var colon = address.LastIndexOf(':');
-         if (colon > 0)
+         // 只有唯一冒号才是「host:port」；裸 IPv6（::1 / 2001:db8::1）含多个冒号，整体当主机
+         if (address.Count(c => c == ':') == 1)
          {
-             var host = address[..colon];
-             var portStr = address[(colon + 1)..];
-             if (int.TryParse(portStr, out var p) && p > 0) return (host, p);
+             var idx = address.IndexOf(':');
+             var host = address[..idx];
+             var portStr = address[(idx + 1)..];
+             if (!string.IsNullOrWhiteSpace(host) && int.TryParse(portStr, out var p) && p is > 0 and <= 65535)
+                 return (host, p);
          }


─── PCL.Neo/ViewModels/Home/HomeViewModel.cs:153-154 ───
[bug · medium] `Dispose()` only unsubscribes from settings; an in-flight `ListInstalledAsync` keeps
running and, after the `await`, this (already disposed) instance still mutates shared state: it
rewrites the singleton `_settings.LastVersionId` (line 170, and again via
`OnSelectedInstanceChanged` → line 374) and can even spawn one more `pclcli installed` through
`_refreshPending` in `finally`. Since `HomeViewModel` is transient, navigating away during a scan
lets the stale instance overwrite the version id that the newly created Home page just persisted
(e.g. it can reset it to "" when the new directory is empty). Add a `_disposed` flag (set in
`Dispose`) and bail out right after the await / before the pending re-run.

              var list = await _backend.ListInstalledAsync(_settings.GameDirectory);
+             if (_disposed) return;
              var previous = SelectedInstance?.Id;


─── PCL.Neo/ViewModels/Home/HomeViewModel.cs:262-263 ───
[bug · low] `EnableRaisingEvents = true` is set before the `Exited` handler is attached. If `pclcli`
dies (or exits) between those two statements, the event is raised before anyone subscribes and is
lost: `result` is never completed, `IsLaunching` stays `true` forever (the button is stuck on "启动中…"
and every later click is a no-op) and `RestoreMainWindow()` never runs. Attach the `Exited` handler
first and only then enable raising events (optionally also check `proc.HasExited` right after
subscribing).



─── PCL.Neo/ViewModels/Home/HomeViewModel.cs:157-157 ───
[bug · low] `OrderByDescending(v => v.Id, StringComparer.OrdinalIgnoreCase)` is a plain lexical
sort, so the list is not ordered by version: with instances `1.9.4`, `1.20.1`, `1.21.4` the result
is `1.9.4, 1.21.4, 1.20.1`. Since this list is the user-facing version picker, use a
version-aware/natural comparer (or the version folder's write time) instead of raw string ordering.



─── PCL.Neo/Services/LauncherSettings.cs:119-120 ───
[bug · medium] `File.WriteAllText` truncates the file before writing, so a crash/power loss (or an
overlapping `Save()` from the timer thread) leaves `settings.json` truncated. On the next start
`Load()` swallows the resulting `JsonException` and silently falls back to defaults, and the next
debounced `Save()` then persists those defaults — the user loses memory/Java/directory/player
settings without any notice. Write to a temp file and replace atomically, and log the load failure
(e.g. via `LogService`) instead of only `Console.WriteLine`.

-             File.WriteAllText(ConfigFile,
+             var tmp = ConfigFile + ".tmp";
+             File.WriteAllText(tmp,
                  JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
+             File.Move(tmp, ConfigFile, overwrite: true);


─── PCL.Neo/Services/LauncherSettings.cs:21-21 ───
[test · low] This persistence layer is a critical path with no tests, and the hard-coded static
`ConfigFile`/`ConfigDirectory` make it impossible to exercise from `PCL.Neo.Tests` (the constructor
always loads the real user file). Consider making the path injectable (or at least overridable) and
adding round-trip tests covering: defaults when the file is missing, every field in `SettingsData` ↔
`Load()` ↔ `Save()` staying in sync, and a corrupted/partial JSON file. The three-place sync
(property, `Load`, `Save`, DTO) is exactly where a new setting silently gets dropped.



─── PCL.Neo/ViewModels/Setup/SetupSubViewModel.cs:81-82 ───
[bug · medium] 「后台设置」里的调试桥开关是“假开始”：`DebugBridgeService.Start()` 只在
`App.OnFrameworkInitializationCompleted` 里调一次，`SetupSubViewModel` 没有注入该服务、也没有在开关变化时
`Start()`/`Stop()`。结果是运行期勾选后 `pclmcp` 并不会被拉起（取消勾选也不会停掉已在跑的进程），但 `ServiceStatusText`
立刻显示“已开启（http://127.0.0.1:7322）”，用户会以为调试口已可用，必须重启启动器才真正生效。建议注入单例 `DebugBridgeService`，在
`EnableDebugBridge` 变化时同步调用 `Start()`/`Stop()`（注意 `Start()` 自身没有 `_process != null`
幂等保护，需要先判空或由服务侧补上）。

              if (e.PropertyName == nameof(LauncherSettings.EnableDebugBridge))
+             {
+                 // 运行期开关必须同步拉起 / 停止 pclmcp，否则只有重启启动器才生效
+                 if (Settings.EnableDebugBridge) _debugBridge.Start();
+                 else _debugBridge.Stop();
                  OnPropertyChanged(nameof(ServiceStatusText));
+             }


─── PCL.Neo/ViewModels/Setup/SetupSubViewModel.cs:379-382 ───
[bug · medium] `CopyLog` 既没有 try/catch 也没有失败反馈：`Clipboard.SetTextAsync` 在 Windows 剪贴板被其它程序占用时会抛
`COMException`，而 `[RelayCommand]` 生成的 `AsyncRelayCommand` 默认 `FlowExceptionsToTaskScheduler =
false`，异常会在 UI 线程重抛导致整个启动器崩溃；反过来 `MainWindow`/`Clipboard` 为 null
时又静默什么都不做，用户点“复制”没有任何反应。同文件其它命令（`BrowseGameDirectory` / `OpenLogFile` /
`DetectJava`）都做了兜底，这里建议保持一致：判空给出日志提示，并 catch 后写 `_log.Error`。

+         try
+         {
-         var window = (Avalonia.Application.Current?.ApplicationLifetime
+             var window = (Avalonia.Application.Current?.ApplicationLifetime
-             as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.MainWindow;
+                 as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.MainWindow;
-         var clipboard = window?.Clipboard;
+             var clipboard = window?.Clipboard;
-         if (clipboard is not null) await clipboard.SetTextAsync(text);
+             if (clipboard is null)
+             {
+                 _log.Warn("复制日志失败：无法访问剪贴板");
+                 return;
+             }
+ 
+             await clipboard.SetTextAsync(text);
+         }
+         catch (Exception ex)
+         {
+             _log.Error($"复制日志失败：{ex.Message}");
+         }


─── PCL.Neo/ViewModels/Setup/SetupSubViewModel.cs:132-132 ───
[maintainability · low] 调试桥地址在这里硬编码了一份，和 `DebugBridgeService.DefaultHost` / `DefaultPort` / `Url`
重复（pclmcp 的实际监听端口由服务侧常量决定）。一旦服务侧改端口，界面文案会继续显示旧地址，且没有任何编译期提示。建议直接复用服务的公开常量（注入实例用 `Url` 更好）。

-     public string DebugUrl => "http://127.0.0.1:7322";
+     public string DebugUrl => $"http://{DebugBridgeService.DefaultHost}:{DebugBridgeService.DefaultPort}";


─── PCL.Neo/ViewModels/Setup/SetupSubViewModel.cs:132-132 ───
[maintainability · low] （更正上一条建议的格式）调试桥地址硬编码了一份，和 `DebugBridgeService.DefaultHost` / `DefaultPort` /
`Url` 重复。一旦服务侧改端口，界面文案会继续显示旧地址且无编译期提示，建议复用服务公开常量。

-     public string DebugUrl => "http://127.0.0.1:7322";
+     public string DebugUrl => $"http://{DebugBridgeService.DefaultHost}:{DebugBridgeService.DefaultPort}";

