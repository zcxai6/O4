using System;
using System.IO;
using System.Runtime.Versioning;

namespace PCL.Neo.Services;

/// <summary>
/// GPU 偏好服务：给 Java 可执行文件标记"用独显还是集显"。
/// 移植自 PCL-Community/PCL-CE 的 IGpuPreferenceService + WindowsGpuPreferenceService。
/// 只有 Windows 支持（写 HKCU\Software\Microsoft\DirectX\UserGpuPreferences），
/// 该键在当前用户下可写，不需要提权子进程；macOS / Linux 平台无此机制，空实现。
/// </summary>
public static class GpuPreferenceService
{
    /// <summary>当前平台是否支持 GPU 偏好设置。</summary>
    public static bool IsSupported => OperatingSystem.IsWindows();

    /// <summary>
    /// 设置 java.exe 的 GPU 偏好。非 Windows 平台或 preference=0（不设置）时直接返回。
    /// </summary>
    /// <param name="javaExePath">java.exe 绝对路径</param>
    /// <param name="preference">0=不设置，1=节能（集显），2=高性能（独显）</param>
    /// <returns>是否成功应用；跳过也算成功（返回 true）。</returns>
    public static bool Apply(string? javaExePath, int preference, Action<string>? log = null)
    {
        if (preference is < 0 or > 2)
            preference = 0;
        if (preference == 0)
            return true;
        if (!IsSupported)
        {
            log?.Invoke("GPU 偏好仅 Windows 支持，当前平台跳过。");
            return true;
        }
        if (string.IsNullOrWhiteSpace(javaExePath) || !File.Exists(javaExePath))
        {
            log?.Invoke($"GPU 偏好跳过：Java 路径无效（{javaExePath}）");
            return false;
        }

        try
        {
            SetWindows(javaExePath, preferHighPerformance: preference == 2);
            log?.Invoke($"已设置 Java GPU 偏好：{(preference == 2 ? "高性能" : "节能")}");
            return true;
        }
        catch (Exception ex)
        {
            log?.Invoke($"GPU 偏好设置失败：{ex.Message}");
            return false;
        }
    }

    [SupportedOSPlatform("windows")]
    private static void SetWindows(string javaExePath, bool preferHighPerformance)
    {
        const string keyPath = @"Software\Microsoft\DirectX\UserGpuPreferences";
        var executable = Path.GetFullPath(javaExePath);
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(keyPath);
        if (key is null)
            throw new InvalidOperationException("无法打开注册表 UserGpuPreferences 键");
        // 与 PCL-CE 一致：GpuPreference=2 → 高性能（独显），=0 → 节能（集显）
        key.SetValue(executable, preferHighPerformance ? "GpuPreference=2;" : "GpuPreference=0;",
            Microsoft.Win32.RegistryValueKind.String);
    }
}
