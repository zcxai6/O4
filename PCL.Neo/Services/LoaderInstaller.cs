using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PCL.Neo.Services;

/// <summary>
/// 加载器安装：全部在启动器内部用后台 Java 进程完成，不弹外部安装器窗口。
/// 做法照抄 PCL2 —— OptiFine 直接调安装器里的 <c>optifine.Installer</c> 类，
/// Forge/NeoForge 用安装器的 <c>--installClient</c>（无界面），输出重定向成日志。
/// </summary>
public static class LoaderInstaller
{
    /// <summary>安装结果。</summary>
    public sealed record Result(bool Ok, string VersionId, string Message);

    /// <summary>macOS 上 OptiFine 安装器认死的游戏目录（user.home/Library/Application Support/minecraft）。</summary>
    private static readonly string MacMinecraftSuffix =
        Path.Combine("Library", "Application Support", "minecraft");

    /// <summary>
    /// 装 OptiFine：<c>java -Duser.home=&lt;home&gt; -cp OptiFine.jar optifine.Installer</c>。
    /// 要求目标游戏目录里已经装好对应原版（OptiFine 要拿原版 jar 打补丁）。
    /// </summary>
    public static async Task<Result> InstallOptifineAsync(string jarPath, string mcVersion, string gameRoot,
        string javaExe, string expectedId, Action<string> log, CancellationToken ct = default)
    {
        // 安装器只会往 user.home 下那个固定目录写，所以把 user.home 指到能让它落到 gameRoot 的位置
        var fakeHome = await PrepareOptifineHomeAsync(gameRoot, ct);
        var createdHome = fakeHome.Created;

        var args = $"-Duser.home=\"{fakeHome.Path}\" -cp \"{jarPath}\" optifine.Installer";
        log($"运行 OptiFine 安装器：{javaExe} {args}");

        var psi = new ProcessStartInfo
        {
            FileName = javaExe,
            Arguments = args,
            WorkingDirectory = gameRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        var versionJson = Path.Combine(gameRoot, "versions", expectedId, expectedId + ".json");
        var versionJar = Path.Combine(gameRoot, "versions", expectedId, expectedId + ".jar");

        // 先把上一次安装的产物挪走（必须在起进程之前）：只有「这次运行写出来的文件」才算装好。
        // 否则重装时旧文件会在 2 秒后被误判成完成，把还在打补丁的安装器杀掉。
        var jsonBak = versionJson + ".pclbak";
        var jarBak = versionJar + ".pclbak";
        if (File.Exists(versionJson) && !MoveAside(versionJson, jsonBak))
        {
            if (createdHome) TryDeleteTempHome(fakeHome.Path);
            return new Result(false, "", "已存在的版本文件无法备份，安装中止：" + versionJson);
        }

        if (File.Exists(versionJar) && !MoveAside(versionJar, jarBak))
        {
            RestoreBackup(jsonBak, versionJson);
            if (createdHome) TryDeleteTempHome(fakeHome.Path);
            return new Result(false, "", "已存在的版本 jar 无法备份，安装中止：" + versionJar);
        }

        Process? p;
        try
        {
            p = ChildProcessRegistry.Start(psi);
        }
        catch (Exception ex)
        {
            RestoreBackup(jsonBak, versionJson);
            RestoreBackup(jarBak, versionJar);
            if (createdHome) TryDeleteTempHome(fakeHome.Path);
            return new Result(false, "", "启动 OptiFine 安装器失败：" + ex.Message);
        }

        if (p is null)
        {
            RestoreBackup(jsonBak, versionJson);
            RestoreBackup(jarBak, versionJar);
            if (createdHome) TryDeleteTempHome(fakeHome.Path);
            return new Result(false, "", "启动 OptiFine 安装器失败");
        }

        var lines = 0;
        var last = "";
        // stdout / stderr 两个回调线程并发写 last，不加锁会读到撕裂/过期的值
        var lineLock = new object();

        void OnLine(string? data)
        {
            if (string.IsNullOrWhiteSpace(data)) return;
            Interlocked.Increment(ref lines);
            var text = data.Trim();
            lock (lineLock)
            {
                last = text;
            }

            log("[OptiFine] " + text);
        }

        p.OutputDataReceived += (_, e) => OnLine(e.Data);
        p.ErrorDataReceived += (_, e) => OnLine(e.Data);
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();

        var installed = false;

        try
        {
            var deadline = DateTime.UtcNow.AddMinutes(8);
            var doneAt = DateTime.MinValue;

            while (DateTime.UtcNow < deadline)
            {
                if (ct.IsCancellationRequested)
                {
                    TryKill(p);
                    return new Result(false, "", "安装已取消");
                }

                // 安装器打完补丁才写版本文件；两者都齐了再给它 2 秒收尾，然后收掉进程
                // （它跑完不会自己退：Swing 的事件线程是前台线程）
                if (File.Exists(versionJson) && File.Exists(versionJar))
                {
                    doneAt = doneAt == DateTime.MinValue ? DateTime.UtcNow : doneAt;
                    if ((DateTime.UtcNow - doneAt).TotalSeconds >= 2) break;
                }

                if (p.HasExited) break;
                await Task.Delay(400, ct);
            }

            if (!p.HasExited)
            {
                log("OptiFine 安装器已完成写入，关闭后台进程");
                TryKill(p);
            }

            // 等它真正退出，最多 20 秒；等不到也无所谓，文件已经在了
            try
            {
                await p.WaitForExitAsync(CancellationToken.None)
                    .WaitAsync(TimeSpan.FromSeconds(20));
            }
            catch (TimeoutException)
            {
                log("OptiFine 安装器未在 20 秒内退出，忽略");
            }

            if (File.Exists(versionJson) && File.Exists(versionJar))
            {
                installed = true;
                log($"OptiFine 安装完成：{expectedId}（安装器输出 {lines} 行，退出码 {SafeExitCode(p)}）");
                return new Result(true, expectedId, "安装完成");
            }

            // 失败时给出可读原因（安装器的报错都打在最后几行里）
            string tail;
            lock (lineLock)
            {
                tail = last.Length > 0 ? last : "（没有任何输出）";
            }

            log($"OptiFine 安装失败，末行：{tail}");
            return new Result(false, "", "安装器没有写出 %versions%" + Path.DirectorySeparatorChar + expectedId +
                                         "，末行：" + tail);
        }
        catch (OperationCanceledException ex)
        {
            TryKill(p);
            log($"OptiFine 安装被中断（{ex.GetType().Name}，已输出 {lines} 行）");
            return new Result(false, "", "安装已取消");
        }
        catch (Exception ex)
        {
            TryKill(p);
            log($"OptiFine 安装异常：{ex.GetType().Name} {ex.Message}（已输出 {lines} 行）");
            return new Result(false, "", "安装异常：" + ex.Message);
        }
        finally
        {
            p.Dispose();
            if (createdHome) TryDeleteTempHome(fakeHome.Path);

            // 装成功就丢掉旧产物；失败则把原来的版本还原回去，别让用户白丢一个能跑的实例
            if (installed)
            {
                DeleteQuiet(jsonBak);
                DeleteQuiet(jarBak);
            }
            else
            {
                RestoreBackup(jsonBak, versionJson);
                RestoreBackup(jarBak, versionJar);
            }
        }
    }

    /// <summary>把已有文件改名挪开（返回 false 表示挪不动）。</summary>
    private static bool MoveAside(string path, string bak)
    {
        try
        {
            if (File.Exists(bak)) File.Delete(bak);
            File.Move(path, bak);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void RestoreBackup(string bak, string original)
    {
        try
        {
            if (File.Exists(bak) && !File.Exists(original)) File.Move(bak, original);
        }
        catch
        {
            // 还原失败只能留着 .pclbak
        }
    }

    private static void DeleteQuiet(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // 无所谓
        }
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

    /// <summary>
    /// 让 OptiFine 安装器写到 gameRoot：它的目标目录是
    /// <c>user.home/Library/Application Support/minecraft</c>。
    /// 如果 gameRoot 正好是这个结构就直接用真实 home；否则建一个临时 home，
    /// 在里面把那层目录软链到 gameRoot。
    /// </summary>
    private static Task<(string Path, bool Created)> PrepareOptifineHomeAsync(string gameRoot,
        CancellationToken ct)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var standard = Path.Combine(home, MacMinecraftSuffix);
        if (Path.GetFullPath(standard).TrimEnd('/') == Path.GetFullPath(gameRoot).TrimEnd('/'))
            return Task.FromResult((home, false));

        if (!OperatingSystem.IsMacOS())
        {
            // Windows/Linux 上安装器用 %appdata%/.minecraft 或 ~/.minecraft，
            // 这里退回 user.home（由调用方保证 gameRoot 是默认目录）
            return Task.FromResult((home, false));
        }

        var tempHome = Path.Combine(Path.GetTempPath(), "pclneo-of-home-" + Guid.NewGuid().ToString("N")[..8]);
        var linkParent = Path.Combine(tempHome, "Library", "Application Support");
        Directory.CreateDirectory(linkParent);

        var link = Path.Combine(linkParent, "minecraft");
        try
        {
            Directory.CreateSymbolicLink(link, gameRoot);
        }
        catch (Exception)
        {
            // 不支持符号链接时退回真实 home（至少对默认目录是对的）
            TryDeleteDir(tempHome);
            return Task.FromResult((home, false));
        }

        return Task.FromResult((tempHome, true));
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

    private static void TryDeleteDir(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, true);
        }
        catch
        {
            // 清理失败无所谓
        }
    }

    /// <summary>
    /// 清理临时 home。**绝不能递归删**：里面有个指向玩家游戏目录的软链，
    /// 递归删除有可能顺着链把存档一起带走。这里只先删链接本身，再删空的父目录。
    /// </summary>
    private static void TryDeleteTempHome(string tempHome)
    {
        var link = Path.Combine(tempHome, "Library", "Application Support", "minecraft");
        try
        {
            // Directory.Delete 非递归：只摘掉软链，不碰目标
            if (Directory.Exists(link) || File.Exists(link)) Directory.Delete(link);
        }
        catch
        {
            return; // 链接都摘不掉就别继续了，宁可留个空壳
        }

        try
        {
            var parent = Path.Combine(tempHome, "Library", "Application Support");
            if (Directory.Exists(parent) && Directory.GetFileSystemEntries(parent).Length == 0)
                Directory.Delete(parent);
            var lib = Path.Combine(tempHome, "Library");
            if (Directory.Exists(lib) && Directory.GetFileSystemEntries(lib).Length == 0)
                Directory.Delete(lib);
            if (Directory.Exists(tempHome) && Directory.GetFileSystemEntries(tempHome).Length == 0)
                Directory.Delete(tempHome);
        }
        catch
        {
            // 留个空目录无所谓
        }
    }

    /// <summary>在 versions 目录里找新出现的版本（重装同版本时用 expected 兜底）。</summary>
    public static string FindNewVersion(string gameRoot, System.Collections.Generic.HashSet<string> before,
        params string[] guesses)
    {
        var dir = Path.Combine(gameRoot, "versions");
        if (!Directory.Exists(dir)) return "";
        var after = Directory.GetDirectories(dir).Select(Path.GetFileName).OfType<string>().ToHashSet();
        var added = after.Where(n => !before.Contains(n)).ToList();
        if (added.Count == 1) return added[0];
        if (added.Count > 1) return added.OrderByDescending(n => n.Length).First();
        return guesses.FirstOrDefault(g => g.Length > 0 && after.Contains(g)) ?? "";
    }
}
