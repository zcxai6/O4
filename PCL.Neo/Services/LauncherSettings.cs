using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;

namespace PCL.Neo.Services;

/// <summary>
/// 启动器设置（对应 PCL 的「设置」页），持久化到用户配置目录。
/// 内存 / 游戏目录 / Java 路径 / 下载源 / 界面动画 / 外观自定义。
///
/// 2026-11-07 实测修复：项目开了 PublishTrimmed + PublishSingleFile，反射式
/// JsonSerializer.Serialize/Deserialize（IL2026）在裁剪后会失效，Save() 抛异常被
/// 吞到 Console，导致 settings.json 从未生成 —— 用户看到的就是「一关配置就没了」。
/// 现在读写全部走 Utf8JsonWriter / JsonDocument，零反射；写盘用临时文件 + 原子替换。
/// </summary>
public sealed partial class LauncherSettings : ObservableObject
{
    /// <summary>
    /// 配置目录（10b）：统一走 <see cref="Const.ConfigRoot"/> ——
    /// macOS 仍是 ~/Library/Application Support/PCL.o4-portable；
    /// Windows / Linux 是「启动器可执行文件旁边/PCL.o4」。
    /// </summary>
    public static string ConfigDirectory => Const.ConfigRoot;

    public static string ConfigFile { get; } = Path.Combine(ConfigDirectory, "settings.json");

    /// <summary>默认游戏目录：与官方启动器保持一致。</summary>
    public static string DefaultGameDirectory { get; } = OperatingSystem.IsMacOS()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Library", "Application Support", "minecraft")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft");

    [ObservableProperty] private int _maxMemoryMb = 4096;
    [ObservableProperty] private int _minMemoryMb = 512;
    [ObservableProperty] private string _gameDirectory = DefaultGameDirectory;
    [ObservableProperty] private string _javaPath = string.Empty;
    [ObservableProperty] private bool _useMirror;
    [ObservableProperty] private bool _enableAnimation = true;

    // ---------------- 3(b) 外观自定义 ----------------
    /// <summary>主题色相 0–360，默认 214（PCL2 蓝）。</summary>
    [ObservableProperty] private int _themeHue = 214;

    /// <summary>顶栏强调色 HEX（#RRGGBB）；留空表示按 ThemeHue 生成。</summary>
    [ObservableProperty] private string _accentColorHex = string.Empty;

    /// <summary>窗口背景色 HEX（#RRGGBB）；留空表示用默认渐变背景。</summary>
    [ObservableProperty] private string _backgroundColorHex = string.Empty;

    /// <summary>全局字体族名；留空表示系统默认字体。</summary>
    [ObservableProperty] private string _fontFamilyName = string.Empty;

    /// <summary>全局字号缩放 0.8–1.4，作用于所有引用动态字号资源的控件。</summary>
    [ObservableProperty] private double _fontSizeScale = 1.0;

    /// <summary>设置页分类切换动画（与窗口/导航动画分开控制）。</summary>
    [ObservableProperty] private bool _enablePageAnimation = true;

    [ObservableProperty] private string _playerName = "Player";

    /// <summary>启动选项：启动游戏后自动加入指定服务器（关闭时完全不传 --server）。</summary>
    [ObservableProperty] private bool _autoJoinServer;

    /// <summary>启动选项：服务器地址，支持 host 或 host:port；不填端口时默认 25565。</summary>
    [ObservableProperty] private string _joinServerAddress = string.Empty;

    /// <summary>下载设置：同时进行的后台下载任务上限（真实作用于 DownloadManager 的调度队列）。</summary>
    [ObservableProperty] private int _maxConcurrentDownloads = 4;

    /// <summary>上次选中的实例（首页「选择实例」记忆）。</summary>
    [ObservableProperty] private string _lastVersionId = string.Empty;

    /// <summary>首页「后台启动」：启动游戏后隐藏主窗口，游戏退出再恢复。</summary>
    [ObservableProperty] private bool _backgroundLaunch;

    /// <summary>陶瓦联机核心随启动器保持后台运行（基于开源 EasyTier 的虚拟局域网）。</summary>
    [ObservableProperty] private bool _taowaKeepAlive = true;

    /// <summary>网络端口调试桥（pclmcp）：默认开启，可在「设置 → 后台设置」关闭。仅监听 127.0.0.1。</summary>
    [ObservableProperty] private bool _enableDebugBridge = true;

    /// <summary>
    /// GPU 偏好：0=不设置（默认）、1=节能（集显）、2=高性能（独显）。仅 Windows 生效，其余平台忽略。
    /// </summary>
    [ObservableProperty] private int _gpuPreference;

    /// <summary>加载中：避免 Load() 触发的属性变更又回写文件。</summary>
    private bool _loading;

    private readonly object _saveLock = new();
    private Timer? _saveTimer;

    public LauncherSettings()
    {
        Load();
        PropertyChanged += (_, _) =>
        {
            if (!_loading) ScheduleSave();
        };

        // 首次启动（或配置文件被误删）立刻写一份默认配置，保证文件一定存在。
        // 旧实现只在「属性变化」和「退出」时才写，加上裁剪后序列化失败，用户就永远看不到文件。
        if (!File.Exists(ConfigFile)) Save();
    }

    /// <summary>延迟 400ms 合并写盘，避免拖动滑块时高频 IO。</summary>
    private void ScheduleSave()
    {
        lock (_saveLock)
        {
            _saveTimer?.Dispose();
            _saveTimer = new Timer(_ => Save(), null, 400, Timeout.Infinite);
        }
    }

    public void Save()
    {
        lock (_saveLock)
        {
            _saveTimer?.Dispose();
            _saveTimer = null;
            SaveCore();
        }
    }

    /// <summary>
    /// 9(b) 退出前调用：停掉延迟写定时器并立刻落盘。
    /// 刻意**不**再永久禁用后续保存 —— macOS 上 Closing 可能先于进程真正结束，
    /// 旧实现里 _stopped=true 一旦置上，关窗后所有设置改动就再也写不进去了。
    /// </summary>
    public void FlushAndStop() => Save();

    private void SaveCore()
    {
        try
        {
            Directory.CreateDirectory(ConfigDirectory);
            var tmp = ConfigFile + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var w = new Utf8JsonWriter(fs, new JsonWriterOptions { Indented = true }))
            {
                w.WriteStartObject();
                w.WriteNumber("MaxMemoryMb", MaxMemoryMb);
                w.WriteNumber("MinMemoryMb", MinMemoryMb);
                w.WriteString("GameDirectory", GameDirectory);
                w.WriteString("JavaPath", JavaPath);
                w.WriteBoolean("UseMirror", UseMirror);
                w.WriteBoolean("EnableAnimation", EnableAnimation);
                w.WriteNumber("ThemeHue", ThemeHue);
                w.WriteString("AccentColorHex", AccentColorHex);
                w.WriteString("BackgroundColorHex", BackgroundColorHex);
                w.WriteString("FontFamilyName", FontFamilyName);
                w.WriteNumber("FontSizeScale", FontSizeScale);
                w.WriteBoolean("EnablePageAnimation", EnablePageAnimation);
                w.WriteString("PlayerName", PlayerName);
                w.WriteBoolean("AutoJoinServer", AutoJoinServer);
                w.WriteString("JoinServerAddress", JoinServerAddress);
                w.WriteNumber("MaxConcurrentDownloads", MaxConcurrentDownloads);
                w.WriteString("LastVersionId", LastVersionId);
                w.WriteBoolean("BackgroundLaunch", BackgroundLaunch);
                w.WriteBoolean("TaowaKeepAlive", TaowaKeepAlive);
                w.WriteBoolean("EnableDebugBridge", EnableDebugBridge);
                w.WriteNumber("GpuPreference", GpuPreference);
                w.WriteEndObject();
            }

            // 原子替换：写一半崩溃时旧文件仍在，不会出现空文件把配置「清空」
            File.Move(tmp, ConfigFile, overwrite: true);
        }
        catch (Exception ex)
        {
            LogFailure($"[Settings] 保存失败：{ConfigFile} · {ex.GetType().Name} {ex.Message}");
            try
            {
                var tmp = ConfigFile + ".tmp";
                if (File.Exists(tmp)) File.Delete(tmp);
            }
            catch { /* 清理临时文件失败不影响主流程 */ }
        }
    }

    public void Load()
    {
        _loading = true;
        try
        {
            if (!File.Exists(ConfigFile)) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(ConfigFile));
            var r = doc.RootElement;

            // 损坏或被手改过的配置里可能塞进不合理数值，统一夹到 Slider 的取值范围，
            // 且最小内存不能超过最大内存（旧实现只有并发数做了 clamp）。
            MaxMemoryMb = Math.Clamp(GetInt(r, "MaxMemoryMb", 4096), 512, 32768);
            MinMemoryMb = Math.Clamp(GetInt(r, "MinMemoryMb", 512), 128, MaxMemoryMb);
            GameDirectory = GetString(r, "GameDirectory", DefaultGameDirectory);
            if (string.IsNullOrWhiteSpace(GameDirectory)) GameDirectory = DefaultGameDirectory;
            JavaPath = GetString(r, "JavaPath", string.Empty);
            UseMirror = GetBool(r, "UseMirror", false);
            EnableAnimation = GetBool(r, "EnableAnimation", true);
            ThemeHue = Math.Clamp(GetInt(r, "ThemeHue", 214), 0, 360);
            AccentColorHex = GetString(r, "AccentColorHex", string.Empty);
            BackgroundColorHex = GetString(r, "BackgroundColorHex", string.Empty);
            FontFamilyName = GetString(r, "FontFamilyName", string.Empty);
            FontSizeScale = Math.Clamp(GetDouble(r, "FontSizeScale", 1.0), 0.8, 1.4);
            EnablePageAnimation = GetBool(r, "EnablePageAnimation", true);
            PlayerName = GetString(r, "PlayerName", "Player");
            if (string.IsNullOrWhiteSpace(PlayerName)) PlayerName = "Player";
            AutoJoinServer = GetBool(r, "AutoJoinServer", false);
            JoinServerAddress = GetString(r, "JoinServerAddress", string.Empty);
            MaxConcurrentDownloads = Math.Clamp(GetInt(r, "MaxConcurrentDownloads", 4), 1, 8);
            LastVersionId = GetString(r, "LastVersionId", string.Empty);
            BackgroundLaunch = GetBool(r, "BackgroundLaunch", false);
            TaowaKeepAlive = GetBool(r, "TaowaKeepAlive", true);
            EnableDebugBridge = GetBool(r, "EnableDebugBridge", true);
            GpuPreference = Math.Clamp(GetInt(r, "GpuPreference", 0), 0, 2);
        }
        catch (Exception ex)
        {
            LogFailure($"[Settings] 读取失败：{ConfigFile} · {ex.GetType().Name} {ex.Message}");
            LogFailure("[Settings] 若 Windows 上装在 Program Files 等只读目录，请以管理员运行或移到可写目录。");
            QuarantineCorruptFile();
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>损坏的配置先改名留档，不让随后的默认写盘把它彻底冲掉。</summary>
    private static void QuarantineCorruptFile()
    {
        try
        {
            if (!File.Exists(ConfigFile)) return;
            var backup = Path.Combine(ConfigDirectory,
                $"settings.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            File.Move(ConfigFile, backup, overwrite: true);
            LogFailure($"[Settings] 已把损坏配置留档为 {backup}");
        }
        catch (Exception ex)
        {
            LogFailure($"[Settings] 配置留档失败：{ex.Message}");
        }
    }

    private static int GetInt(JsonElement r, string name, int fallback) =>
        r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n)
            ? n : fallback;

    private static double GetDouble(JsonElement r, string name, double fallback) =>
        r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var n)
            ? n : fallback;

    private static bool GetBool(JsonElement r, string name, bool fallback) =>
        r.TryGetProperty(name, out var v) &&
        v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : fallback;

    private static string GetString(JsonElement r, string name, string fallback) =>
        r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? fallback : fallback;

    /// <summary>Console 在 .app 里不可见，失败必须同时落到启动器日志才能被看见。</summary>
    private static void LogFailure(string message)
    {
        Console.WriteLine(message);
        try
        {
            Ioc.Default.GetService<LogService>()?.Append("ERR", message);
        }
        catch { /* 日志本身失败不能再把设置流程带崩 */ }
    }
}
