using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;

namespace PCL.Neo.Services;

/// <summary>
/// pclcpp 对外 C ABI（v1）的 P/Invoke 声明。
/// 边界协议：UTF-8 JSON 字符串 + int，opaque handle；异常不跨 C 边界。
/// 用 DllImport 而非反射式序列化，裁剪（PublishTrimmed）后依然可用。
/// </summary>
internal static class PclAbiNative
{
    private const string Lib = "pcl";

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int pcl_abi_version();

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    internal static extern IntPtr pcl_create(string configJson);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    internal static extern int pcl_launch(IntPtr handle, string requestJson,
        out IntPtr outJson, out int outLen);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void pcl_free_string(IntPtr s);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void pcl_destroy(IntPtr handle);
}

/// <summary>
/// 9(a) 落地到主启动器：在进程内直接调用 pclcpp 的 C ABI，而不是只靠 pclcli 子进程。
/// 启动时做一次能力协商（pcl_abi_version + op=version，不联网），结果进日志并显示在
/// 「设置 → 关于与鸣谢」。库缺失 / 架构不匹配时优雅降级，不影响启动器其它功能。
/// </summary>
public static class PclNativeBridge
{
    public const int ExpectedAbiVersion = 1;

    private static string LibraryFileName => OperatingSystem.IsWindows() ? "pcl.dll"
        : OperatingSystem.IsMacOS() ? "libpcl.dylib"
        : "libpcl.so";

    public sealed record ProbeResult(bool Available, int AbiVersion, string Capabilities, string Message);

    private static readonly object Sync = new();
    private static ProbeResult? _cached;
    private static bool _resolverInstalled;

    public static ProbeResult Probe()
    {
        lock (Sync) return _cached ??= ProbeCore();
    }

    /// <summary>.app 里库在 Contents/Resources；Linux/Windows 与可执行文件同目录。</summary>
    private static string[] CandidatePaths()
    {
        var baseDir = AppContext.BaseDirectory;
        var name = LibraryFileName;
        return
        [
            Path.GetFullPath(Path.Combine(baseDir, "..", "Resources", name)),
            Path.Combine(baseDir, name),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..",
                "mac-publish-assets", "pcl", name))
        ];
    }

    private static IntPtr ResolveLibrary(string name, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!string.Equals(name, "pcl", StringComparison.Ordinal)) return IntPtr.Zero;
        foreach (var path in CandidatePaths())
        {
            if (!File.Exists(path)) continue;
            if (NativeLibrary.TryLoad(path, out var handle)) return handle;
        }
        return IntPtr.Zero;
    }

    private static void EnsureResolver()
    {
        if (_resolverInstalled) return;
        NativeLibrary.SetDllImportResolver(typeof(PclAbiNative).Assembly, ResolveLibrary);
        _resolverInstalled = true;
    }

    private static ProbeResult ProbeCore()
    {
        var path = CandidatePaths().FirstOrDefault(File.Exists);
        if (path is null)
            return new ProbeResult(false, 0, "", $"未找到 {LibraryFileName}，C ABI 能力不可用（不影响 pclcli 子进程路径）");

        IntPtr handle = IntPtr.Zero;
        try
        {
            EnsureResolver();
            var version = PclAbiNative.pcl_abi_version();
            if (version != ExpectedAbiVersion)
                return new ProbeResult(false, version, "",
                    $"C ABI 版本不匹配：核心 v{version}，启动器期望 v{ExpectedAbiVersion}");

            handle = PclAbiNative.pcl_create("{}");
            if (handle == IntPtr.Zero)
                return new ProbeResult(false, version, "", "pcl_create 返回空句柄");

            var rc = PclAbiNative.pcl_launch(handle, "{\"op\":\"version\"}", out var outPtr, out var len);
            var json = outPtr != IntPtr.Zero && len > 0
                ? Marshal.PtrToStringAnsi(outPtr, len) ?? ""
                : "";
            if (outPtr != IntPtr.Zero) PclAbiNative.pcl_free_string(outPtr);

            if (rc != 0)
                return new ProbeResult(false, version, "", $"C ABI 握手失败（rc={rc}）：{json}");

            return new ProbeResult(true, version, json,
                $"C ABI v{version} 已连接 · {Path.GetFileName(path)} · 进程内调用可用");
        }
        catch (Exception ex)
        {
            return new ProbeResult(false, 0, "",
                $"C ABI 加载失败：{ex.GetType().Name} {ex.Message}");
        }
        finally
        {
            if (handle != IntPtr.Zero)
            {
                try { PclAbiNative.pcl_destroy(handle); }
                catch { /* 卸载失败不能再把启动流程带崩 */ }
            }
        }
    }
}
