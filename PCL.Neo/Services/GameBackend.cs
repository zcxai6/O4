using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace PCL.Neo.Services;

/// <summary>版本清单条目（来自 pclcli manifest --json）。</summary>
public sealed record ManifestVersion(string Id, string Type, string Url, string ReleaseTime)
{
    /// <summary>是否正式版（PCL 里区分正式版 / 快照）。</summary>
    public bool IsRelease => Type == "release";
}

/// <summary>单文件下载进度。</summary>
public sealed record DownloadProgress(long Downloaded, long Total)
{
    public double Percent => Total > 0 ? Downloaded * 100.0 / Total : 0;
}

/// <summary>探测到的一个 Java 运行时。</summary>
public sealed record JavaInfo(string Path, string Home, int Major, string Vendor)
{
    public string Display => Major > 0 ? $"Java {Major}" + (string.IsNullOrEmpty(Vendor) ? "" : $" · {Vendor}") : Path;
}

/// <summary>
/// 本地已安装的一个实例。Root / GameDir / ModsDir 由 GameDirectoryResolver 解析，
/// 官方布局、版本隔离与多实例布局下三者不一定相同。
/// </summary>
public sealed record InstalledVersion(
    string Id,
    bool Ready,
    string Root = "",
    string GameDir = "",
    string ModsDir = "",
    string LayoutLabel = "",
    string DeleteTarget = "",
    string Kind = "原版");

/// <summary>
/// 后端桥：调用 pclcpp 的 <c>pclcli</c>（C++ 核心，aria2 下载 / 版本解析 / 启动）。
/// 协议为行分隔 JSON，逐行读取并忽略非 JSON 的日志行。
/// </summary>
public sealed class GameBackend
{
    private const string MirrorBmclapi = "bmclapi";

    public string CliPath { get; }

    public GameBackend()
    {
        CliPath = LocateCli();
        Console.WriteLine($"[GameBackend] pclcli = {CliPath}");
    }

    /// <summary>定位 pclcli：环境变量 → 应用目录 → 开发目录（pclcpp/build/cli）→ PATH。</summary>
    private static string LocateCli()
    {
        var fromEnv = Environment.GetEnvironmentVariable("PCL_NEO_CLI");
        if (!string.IsNullOrWhiteSpace(fromEnv) && File.Exists(fromEnv))
            return fromEnv;

        var baseDir = AppContext.BaseDirectory;

        // 打包后：PCL.Neo.app/Contents/Resources/pclcli（或 MacOS 同级）
        var candidates = new List<string>
        {
            Path.Combine(baseDir, "pclcli"),
            Path.Combine(baseDir, "..", "Resources", "pclcli"),
            Path.Combine(baseDir, "..", "..", "..", "..", "..", "pclcpp", "build", "cli", "pclcli"),
            Path.Combine(baseDir, "..", "..", "..", "..", "..", "..", "pclcpp", "build", "cli", "pclcli")
        };

        foreach (var c in candidates)
        {
            var full = Path.GetFullPath(c);
            if (File.Exists(full))
                return full;
        }

        return "pclcli";
    }

    private ProcessStartInfo CreateStartInfo()
    {
        return new ProcessStartInfo
        {
            FileName = CliPath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
    }

    private ProcessStartInfo BuildStartInfo(string arguments)
    {
        var psi = CreateStartInfo();
        psi.Arguments = arguments;
        return psi;
    }

    /// <summary>
    /// 逐项传参。启动后加入服务器的地址来自用户输入，不能走字符串拼接：
    /// 一个引号就能闭合参数、往启动命令里塞别的开关。
    /// </summary>
    private ProcessStartInfo BuildStartInfo(IEnumerable<string> arguments)
    {
        var psi = CreateStartInfo();
        foreach (var a in arguments) psi.ArgumentList.Add(a);
        return psi;
    }

    /// <summary>拉取版本清单。镜像失败或返回空都回退官方源。</summary>
    public async Task<IReadOnlyList<ManifestVersion>> FetchManifestAsync(bool useMirror,
        CancellationToken ct = default)
    {
        if (!useMirror) return await FetchManifestOnceAsync(false, ct);

        try
        {
            var result = await FetchManifestOnceAsync(true, ct);
            if (result.Count > 0) return result;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // 镜像超时 / 连接被拒 / 进程起不来，都继续走官方源
            Console.WriteLine($"[GameBackend] 镜像清单失败，回退官方源：{ex.Message}");
        }

        return await FetchManifestOnceAsync(false, ct);
    }

    /// <summary>
    /// 读完整 stdout 并等进程退出。stderr 并发排空——只读 stdout 时，
    /// 子进程写满 stderr 管道（~64KB）就会卡住，父进程也跟着卡死。
    /// </summary>
    private static async Task<string> ReadAllAndWaitAsync(Process p, CancellationToken ct)
    {
        var stderr = p.StandardError.ReadToEndAsync(ct);
        var output = await p.StandardOutput.ReadToEndAsync(ct);
        try
        {
            await stderr;
        }
        catch
        {
            // 忽略 stderr 读取失败
        }

        await p.WaitForExitAsync(ct);
        return output;
    }

    private async Task<IReadOnlyList<ManifestVersion>> FetchManifestOnceAsync(bool useMirror,
        CancellationToken ct)
    {
        var args = "manifest --json" + (useMirror ? $" --mirror {MirrorBmclapi}" : "");
        using var p = ChildProcessRegistry.Start(BuildStartInfo(args));
        var output = await ReadAllAndWaitAsync(p, ct);

        var list = new List<ManifestVersion>();
        foreach (var line in output.Split('\n'))
        {
            var s = line.Trim();
            if (!s.StartsWith('{')) continue;
            try
            {
                using var doc = JsonDocument.Parse(s);
                if (!doc.RootElement.TryGetProperty("versions", out var versions)) continue;
                foreach (var v in versions.EnumerateArray())
                {
                    list.Add(new ManifestVersion(
                        v.GetProperty("id").GetString() ?? "",
                        v.GetProperty("type").GetString() ?? "",
                        v.GetProperty("url").GetString() ?? "",
                        v.TryGetProperty("releaseTime", out var rt) ? rt.GetString() ?? "" : ""));
                }
            }
            catch (JsonException)
            {
                // 忽略日志行
            }
        }

        return list;
    }

    /// <summary>下载并安装指定版本，进度通过回调回传。</summary>
    public async Task<bool> DownloadAsync(string versionId, string gameRoot, bool useMirror,
        IProgress<DownloadProgress>? progress = null,
        Action<string>? status = null,
        CancellationToken ct = default)
    {
        var args = $"download \"{versionId}\" --json --root \"{gameRoot}\"";
        if (useMirror) args += $" --mirror {MirrorBmclapi}";

        using var p = ChildProcessRegistry.Start(BuildStartInfo(args));

        // stderr 必须有人持续读：管道缓冲（~64KB）写满后 pclcli 会卡在写，父进程也会卡在读。
        // 这里不按 ct 取消，进程被杀后流自然结束，避免取消时留下没人观察的异常任务。
        var stderrPump = Task.Run(async () =>
        {
            try
            {
                while (await p.StandardError.ReadLineAsync() is { } err)
                {
                    if (!string.IsNullOrWhiteSpace(err)) status?.Invoke(err.Trim());
                }
            }
            catch
            {
                // 进程退出 / 流被关闭
            }
        });

        var ok = false;
        try
        {
            // 不要用 EndOfStream 做循环条件：它是同步阻塞的 peek，
            // 在 UI 线程上会一直卡到下一行输出（网络拉取时就是几秒卡死），而且无视 ct。
            while (await p.StandardOutput.ReadLineAsync(ct) is { } line)
            {
                var s = line.Trim();
                if (!s.StartsWith('{')) continue;
                try
                {
                    using var doc = JsonDocument.Parse(s);
                    var ev = doc.RootElement.TryGetProperty("ev", out var e) ? e.GetString() : null;
                    switch (ev)
                    {
                        case "start":
                            status?.Invoke("开始下载…");
                            break;
                        case "progress":
                            // 用 TryGet 系列：字段缺失/类型不符时宁可丢一帧进度，也不能让读循环抛异常中断
                            if (doc.RootElement.TryGetProperty("downloaded", out var dEl) && dEl.TryGetInt64(out var d)
                                && doc.RootElement.TryGetProperty("total", out var tEl) && tEl.TryGetInt64(out var t))
                                progress?.Report(new DownloadProgress(d, t));
                            break;
                        case "done":
                            ok = doc.RootElement.TryGetProperty("ok", out var okEl)
                                 && okEl.ValueKind == JsonValueKind.True;
                            break;
                    }
                }
                catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException)
                {
                    // 忽略日志行 / 结构不符的事件行
                }
            }

            await p.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            // 取消后子进程不能留着继续往游戏目录写
            TryKill(p);
            throw;
        }
        finally
        {
            try
            {
                await stderrPump;
            }
            catch
            {
                // 忽略
            }
        }

        if (!ok) Console.WriteLine($"[GameBackend] download 未成功，退出码 {SafeExitCode(p)}");
        return ok;
    }

    /// <summary>
    /// 联网增量补全资源文件（assetIndex / objects / natives），不重新下载版本本体。
    /// 对应 pclcli ensure 命令；已有且校验通过的文件会跳过。
    /// </summary>
    public async Task<bool> EnsureAssetsAsync(string versionId, string gameRoot, bool useMirror,
        Action<string>? status = null, CancellationToken ct = default)
    {
        var args = $"ensure \"{versionId}\" --json --root \"{gameRoot}\"";
        if (useMirror) args += $" --mirror {MirrorBmclapi}";
        using var p = ChildProcessRegistry.Start(BuildStartInfo(args));

        var stderrPump = Task.Run(async () =>
        {
            try
            {
                while (await p.StandardError.ReadLineAsync() is { } err)
                    if (!string.IsNullOrWhiteSpace(err)) status?.Invoke(err.Trim());
            }
            catch { }
        });

        var ok = false;
        try
        {
            while (await p.StandardOutput.ReadLineAsync(ct) is { } line)
            {
                var s = line.Trim();
                if (!s.StartsWith('{')) continue;
                try
                {
                    using var doc = JsonDocument.Parse(s);
                    var ev = doc.RootElement.TryGetProperty("ev", out var e) ? e.GetString() : null;
                    if (ev == "start") status?.Invoke("正在检查资源文件…");
                    else if (ev == "done")
                        ok = doc.RootElement.TryGetProperty("ok", out var okEl)
                             && okEl.ValueKind == JsonValueKind.True;
                }
                catch (JsonException) { }
            }
            await p.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException) { TryKill(p); throw; }
        finally
        {
            try { await stderrPump; } catch { }
        }
        return ok;
    }

    private static int SafeExitCode(Process p)
    {
        try
        {
            return p.HasExited ? p.ExitCode : -1;
        }
        catch
        {
            return -1;
        }
    }

    private static void TryKill(Process p)
    {
        try
        {
            if (!p.HasExited) p.Kill(true);
        }
        catch
        {
            // 已经退出
        }
    }

    /// <summary>探测到的 Java 列表（pclcli java --json）。</summary>
    public async Task<IReadOnlyList<JavaInfo>> DetectJavaAsync(CancellationToken ct = default)    {
        using var p = ChildProcessRegistry.Start(BuildStartInfo("java --json"));
        var output = await ReadAllAndWaitAsync(p, ct);
        var list = new List<JavaInfo>();
        foreach (var line in output.Split('\n'))
        {
            var s = line.Trim();
            if (!s.StartsWith('{')) continue;
            try
            {
                using var doc = JsonDocument.Parse(s);
                if (!doc.RootElement.TryGetProperty("javas", out var js)) continue;
                foreach (var j in js.EnumerateArray())
                {
                    list.Add(new JavaInfo(
                        j.TryGetProperty("path", out var pa) ? pa.GetString() ?? "" : "",
                        j.TryGetProperty("home", out var ho) ? ho.GetString() ?? "" : "",
                        j.TryGetProperty("major", out var ma) ? ma.GetInt32() : 0,
                        j.TryGetProperty("vendor", out var ve) ? ve.GetString() ?? "" : ""));
                }
            }
            catch (JsonException)
            {
            }
        }

        return list;
    }

    /// <summary>扫描本地已安装版本（pclcli installed --json，纯本地读盘）。</summary>
    /// <summary>
    /// 列出本地实例。以前只调 pclcli installed --json，C++ 侧只认
    /// .minecraft/versions/&lt;id&gt;/ 这一种布局，用户换成多实例 / 混合目录就会
    /// 「文件不完整」。现在统一走 GameDirectoryResolver 本地扫描三种布局，
    /// 不再为此拉起子进程，也避免路径里带空格时被字符串拼接的参数搞坏。
    /// </summary>
    public Task<IReadOnlyList<InstalledVersion>> ListInstalledAsync(string gameRoot,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var snapshot = GameDirectoryResolver.Resolve(gameRoot);
        IReadOnlyList<InstalledVersion> list = snapshot.Instances
            .Select(i => new InstalledVersion(
                i.Id, i.Ready, i.Root, i.GameDir, i.ModsDir, i.LayoutLabel, i.DeleteTarget, i.Kind))
            .ToList();
        return Task.FromResult(list);
    }

    /// <summary>
    /// 启动游戏：pclcli launch &lt;id&gt; --json --run。
    /// 进程常驻（游戏运行时它就是游戏的父进程），事件按行回传。
    /// 返回进程句柄，调用方持有即可；离开作用域不会杀掉游戏。
    /// serverAddress 非空时追加 --server / --port，实现「直连服务器」。
    /// </summary>
    public Process Launch(string versionId, string gameRoot, string username, int memoryMb,
        Action<string> onEvent, bool useMirror = false, string? javaPath = null,
        string? serverAddress = null, int serverPort = 0, string? gameDir = null)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var args = new List<string>
        {
            "launch", versionId, "--json", "--run", "--root", gameRoot,
            "--username", username, "--memory", memoryMb.ToString(inv)
        };
        // 唯一的布局开关：gameDir 与共享根不同才传，classpath / assets / natives 仍从 --root 拼
        if (!string.IsNullOrWhiteSpace(gameDir) &&
            !string.Equals(gameDir.TrimEnd(Path.DirectorySeparatorChar),
                gameRoot.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
        {
            args.Add("--game-dir");
            args.Add(gameDir);
        }
        if (!string.IsNullOrWhiteSpace(javaPath) && File.Exists(javaPath))
        {
            args.Add("--java");
            args.Add(javaPath!);
        }
        if (!string.IsNullOrWhiteSpace(serverAddress))
        {
            args.Add("--server");
            args.Add(serverAddress!);
            args.Add("--port");
            args.Add(serverPort.ToString(inv));
        }
        if (useMirror)
        {
            args.Add("--mirror");
            args.Add(MirrorBmclapi);
        }

        var p = Process.Start(BuildStartInfo(args))
                ?? throw new InvalidOperationException("无法启动 pclcli");

        _ = Task.Run(async () =>
        {
            try
            {
                while (await p.StandardOutput.ReadLineAsync() is { } line)
                {
                    var s = line.Trim();
                    if (s.StartsWith('{') && s.Contains("\"ev\""))
                    {
                        onEvent(s);
                    }
                    else if (s.Length > 0)
                    {
                        onEvent("LOG " + s);
                    }
                }
            }
            catch
            {
                // 进程被回收时忽略
            }
        });

        // 游戏和 JVM 会把警告打到 stderr；这里必须排空，否则管道写满后游戏自己会卡住
        _ = Task.Run(async () =>
        {
            try
            {
                while (await p.StandardError.ReadLineAsync() is { } err)
                {
                    if (!string.IsNullOrWhiteSpace(err)) onEvent("LOG " + err.Trim());
                }
            }
            catch
            {
                // 进程被回收时忽略
            }
        });

        return p;
    }
}
