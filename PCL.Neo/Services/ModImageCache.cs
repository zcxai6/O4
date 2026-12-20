using Avalonia.Media.Imaging;
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace PCL.Neo.Services;

/// <summary>
/// 8.2.2：Mod 图标 / 头图的异步加载与内存缓存。
/// · 同一 URL 只下一个请求（ConcurrentDictionary + 懒任务），列表滚动不会打爆外链；
/// · 失败返回 null，界面显示占位块而不是白屏或抛异常；
/// · 解码出来的 Bitmap 必须交给 UI 线程使用，调用方负责切回 UI 线程再赋值。
/// </summary>
public static class ModImageCache
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly ConcurrentDictionary<string, Lazy<Task<Bitmap?>>> Cache = new();
    private static readonly SemaphoreSlim Gate = new(6, 6);

    /// <summary>最多缓存多少张图，超过就整体清一次，避免逛久了内存一直涨。</summary>
    private const int MaxCached = 160;

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("O4-Launcher/1.0 (+Modrinth browser)");
        return c;
    }

    public static Task<Bitmap?> GetAsync(string? url, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url) ||
            !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            return Task.FromResult<Bitmap?>(null);

        if (Cache.Count > MaxCached) Clear();

        var lazy = Cache.GetOrAdd(url,
            key => new Lazy<Task<Bitmap?>>(() => DownloadAsync(key), LazyThreadSafetyMode.ExecutionAndPublication));
        return lazy.Value;
    }

    private static async Task<Bitmap?> DownloadAsync(string url)
    {
        await Gate.WaitAsync();
        try
        {
            using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
            if (!resp.IsSuccessStatusCode) return null;

            // 头图可能很大，限制到 8MB，防止外链塞一张巨型图把内存吃满
            var len = resp.Content.Headers.ContentLength ?? 0;
            if (len > 8 * 1024 * 1024) return null;

            await using var src = await resp.Content.ReadAsStreamAsync();
            using var ms = new MemoryStream();
            await src.CopyToAsync(ms);
            if (ms.Length == 0 || ms.Length > 8 * 1024 * 1024) return null;
            ms.Position = 0;
            return new Bitmap(ms);
        }
        catch
        {
            return null;
        }
        finally
        {
            Gate.Release();
        }
    }

    public static void Clear()
    {
        // 只丢引用，不主动 Dispose：Bitmap 可能仍被界面上的 Image 持有，
        // 主动释放会让正在显示的图变空白。交给 GC 回收即可。
        Cache.Clear();
    }
}
