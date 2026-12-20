using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using PCL.Neo.Core.Service.Accounts.Storage;

namespace PCL.Neo.Services;

/// <summary>皮肤/披风管理：本地缓存、按 URL 下载、设置本地皮肤、上传微软正版皮肤。</summary>
public sealed class SkinCapeService
{
    public static string CacheDir => Path.Combine(LauncherSettings.ConfigDirectory, "skins");
    public static string LocalSkinPath => Path.Combine(CacheDir, "current-skin.png");
    public static string LocalCapePath => Path.Combine(CacheDir, "current-cape.png");

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    private static void EnsureDir() => Directory.CreateDirectory(CacheDir);

    /// <summary>按 URL 缓存图片，返回本地绝对路径；失败返回空串。</summary>
    public static async Task<string> EnsureCachedAsync(string url, bool cape = false)
    {
        if (string.IsNullOrWhiteSpace(url)) return "";
        EnsureDir();
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..16];
        var dest = Path.Combine(CacheDir, (cape ? "cape-" : "skin-") + key + ".png");
        if (File.Exists(dest)) return dest;
        try
        {
            var bytes = await Http.GetByteArrayAsync(url);
            await File.WriteAllBytesAsync(dest, bytes);
            return dest;
        }
        catch { return ""; }
    }

    /// <summary>把用户选的本地图片设为当前预览皮肤。</summary>
    public static string SetLocalSkin(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("皮肤文件不存在", path);
        EnsureDir();
        File.Copy(path, LocalSkinPath, true);
        return LocalSkinPath;
    }

    public static string SetLocalCape(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("披风文件不存在", path);
        EnsureDir();
        File.Copy(path, LocalCapePath, true);
        return LocalCapePath;
    }

    /// <summary>当前用于 3D 预览的皮肤：优先本地自定义，其次账号缓存。</summary>
    public static string CurrentSkin()
    {
        if (File.Exists(LocalSkinPath)) return LocalSkinPath;
        var cache = Path.Combine(CacheDir, "account-skin.png");
        return File.Exists(cache) ? cache : "";
    }

    public static string CurrentCape() => File.Exists(LocalCapePath) ? LocalCapePath : "";

    /// <summary>上传皮肤到微软正版账号（multipart/form-data，classic/slim 两种模型）。</summary>
    public static async Task<(bool Ok, string Message)> UploadSkinAsync(MsaAccount account, string path, bool slim = false)
    {
        if (!File.Exists(path)) return (false, "皮肤文件不存在");
        try
        {
            using var content = new MultipartFormDataContent();
            var bytes = await File.ReadAllBytesAsync(path);
            var file = new ByteArrayContent(bytes);
            file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            content.Add(file, "file", Path.GetFileName(path));
            content.Add(new StringContent(slim ? "slim" : "classic"), "variant");
            using var req = new HttpRequestMessage(HttpMethod.Post,
                "https://api.minecraftservices.com/minecraft/profile/skins");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", account.McAccessToken);
            req.Content = content;
            using var resp = await Http.SendAsync(req);
            return resp.IsSuccessStatusCode
                ? (true, "皮肤已上传")
                : (false, $"上传失败：HTTP {(int)resp.StatusCode}");
        }
        catch (Exception ex) { return (false, "上传失败：" + ex.Message); }
    }
}
