using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PCL.Neo;

public static class Const
{
    /// <summary>
    /// 平台路径分隔符。
    /// </summary>
    public static readonly char Sep = System.IO.Path.DirectorySeparatorChar;

    /// <summary>
    /// 平台换行符。
    /// </summary>
    public static readonly string CrLf = Environment.NewLine;

    /// <summary>
    /// 程序的启动路径，以 <see cref="Sep"/> 结尾。
    /// </summary>
    public static readonly string Path = Environment.CurrentDirectory + Sep;

    /// <summary>
    /// 程序本体所在位置，无程序名
    /// </summary>
    public static readonly string PathWithoutName = AppDomain.CurrentDomain.BaseDirectory;

    /// <summary>
    /// 包含程序名的完整路径。
    /// </summary>
    public static readonly string PathWithName = Process.GetCurrentProcess().MainModule!.FileName;

    /// <summary>
    /// 系统是否为64位。
    /// </summary>
    public static readonly bool Is64Os = Environment.Is64BitOperatingSystem;

    /// <summary>
    /// 应用数据目录名。改成带 .dev 后缀是为了与官方 PCL.Neo 并存时
    /// 不共用 settings.json / accounts.json（macOS 上 ApplicationData
    /// 就是 ~/Library/Application Support）。
    /// </summary>
    public const string AppFolderName = "PCL.o4-portable";

    /// <summary>Windows / Linux 的便携配置文件夹名，生成在启动器旁边。</summary>
    public const string PortableFolderName = "PCL.o4-portable";

    /// <summary>
    /// 全程序唯一的「配置根目录」（10b）：
    /// · macOS 保持现状 ~ /Library/Application Support/PCL.o4-portable（用户明确不改 Mac）；
    /// · Windows / Linux 落到「启动器可执行文件同目录/PCL.o4」。
    /// 基准必须用 PathWithName（单文件发布下指向可执行文件本身），不能用 CurrentDirectory —
    /// 后者会被快捷方式或终端的启动位置带偏。
    /// 注意：这里只放配置 / 账号 / 日志，游戏本体（GameDirectory）与下载缓存不在此处。
    /// </summary>
    public static readonly string ConfigRoot = OperatingSystem.IsMacOS()
        ? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Library", "Application Support", AppFolderName)
        : ResolveNonMacConfigRoot();

    private static string ResolveNonMacConfigRoot()
    {
        var exeDir = System.IO.Path.GetDirectoryName(PathWithName)
                     ?? AppDomain.CurrentDomain.BaseDirectory;
        if (CanWrite(exeDir))
            return System.IO.Path.Combine(exeDir, PortableFolderName);

        // deb / 系统目录安装时启动器旁边只读，硬写会让配置静默丢失，退回用户自己的配置目录
        var userConfig = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrWhiteSpace(userConfig))
            userConfig = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        return System.IO.Path.Combine(userConfig, AppFolderName);
    }

    private static bool CanWrite(string dir)
    {
        try
        {
            var probe = System.IO.Path.Combine(dir, ".o4-write-probe");
            System.IO.File.WriteAllText(probe, "");
            System.IO.File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>兼容旧引用的统一入口，现在与 ConfigRoot 同源（不再各写各的 ApplicationData）。</summary>
    public static readonly string AppData = ConfigRoot;

    public enum RunningOs
    {
        Windows,
        Linux,
        MacOs,
        Unknown
    }

    private static RunningOs? _os;

    public static RunningOs Os
    {
        get
        {
            if (_os != null)
            {
                return _os.Value;
            }

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                _os = RunningOs.Windows;
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                _os = RunningOs.Linux;
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                _os = RunningOs.MacOs;
            }
            else
            {
                _os = RunningOs.Unknown;
            }

            return _os.Value;
        }
    }
}
