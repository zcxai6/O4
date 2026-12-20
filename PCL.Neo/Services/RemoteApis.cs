using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace PCL.Neo.Services;

/// <summary>Modrinth 搜索结果中的一个项目。</summary>
public sealed record ModProject(string Id, string Slug, string Title, string Description,
    long Downloads, string IconUrl, string Author)
{
    /// <summary>搜索结果里带的分类标签（8.2.4 筛选 / 卡片展示）。</summary>
    public IReadOnlyList<string> Categories { get; init; } = [];

    /// <summary>最后更新时间（ISO 字符串）。</summary>
    public string Updated { get; init; } = "";

    /// <summary>Modrinth 给的主题色（可选，用于占位图底色）。</summary>
    public int Color { get; init; }

    public string CategoriesText => Categories.Count > 0
        ? string.Join(" · ", Categories.Take(3))
        : "未分类";

    public string UpdatedText => Updated.Length >= 10 ? Updated[..10] : "";

    public string DownloadsText => Downloads >= 1_000_000
        ? $"{Downloads / 1_000_000.0:F1}M 次下载"
        : Downloads >= 1000
            ? $"{Downloads / 1000.0:F0}K 次下载"
            : $"{Downloads} 次下载";
}

/// <summary>Modrinth 项目的某个版本文件。</summary>
public sealed record ModFile(string FileName, string Url, long Size, string VersionName, string Loaders)
{
    public string SizeText => Size >= 1048576 ? $"{Size / 1048576.0:F1} MB" : $"{Size / 1024.0:F0} KB";
}

/// <summary>Modrinth 项目详情（详情页用）。</summary>
public sealed record ModProjectDetail(
    string Id, string Slug, string Title, string Description, string Body,
    string Author, long Downloads, string IconUrl, string Updated, string Created,
    IReadOnlyList<string> Categories, IReadOnlyList<ModGalleryImage> Gallery,
    string ClientSide, string ServerSide, string SourceUrl, string IssuesUrl)
{
    public string DownloadsText => Downloads >= 1_000_000
        ? $"{Downloads / 1_000_000.0:F1}M 次下载"
        : Downloads >= 1000
            ? $"{Downloads / 1000.0:F0}K 次下载"
            : $"{Downloads} 次下载";
}

/// <summary>详情页头图。</summary>
public sealed record ModGalleryImage(string Url, string Title, string Description);

/// <summary>Modrinth 的一个版本（含文件、依赖、支持的游戏版本 / 加载器）。</summary>
public sealed record ModVersion(
    string Id, string Name, string VersionNumber, string Changelog, string Published,
    string VersionType, IReadOnlyList<string> GameVersions, IReadOnlyList<string> Loaders,
    IReadOnlyList<ModFile> Files, IReadOnlyList<ModDependency> Dependencies)
{
    /// <summary>下拉框里显示的一行。</summary>
    public string Label => $"{VersionNumber}　·　{string.Join(" / ", Loaders)}　·　{string.Join(" / ", GameVersions.Take(3))}";

    public string GameVersionsText => GameVersions.Count > 0 ? string.Join("、", GameVersions) : "未标注";
    public string LoadersText => Loaders.Count > 0 ? string.Join("、", Loaders) : "未标注";
}

/// <summary>版本依赖（required 表示缺了就进不去游戏）。</summary>
public sealed record ModDependency(string ProjectId, string VersionId, string Type)
{
    public string TypeText => Type switch
    {
        "required" => "必需",
        "optional" => "可选",
        "incompatible" => "冲突",
        "embedded" => "已内置",
        _ => Type
    };
}

/// <summary>加载器（Forge / Fabric …）的一个可安装版本。</summary>
/// <param name="Label">列表里显示的名字。</param>
/// <param name="Id">加载器版本号（Fabric/Forge/NeoForge 用）。</param>
/// <param name="Note">标签：稳定 / 推荐 / 下载地址等。</param>
/// <param name="Extra">附加信息：NeoForge 的 rawVersion、OptiFine 的下载地址。</param>
public sealed record LoaderBuild(string Label, string Id, string Note, string Extra = "");

/// <summary>
/// 外部网络接口集合（PCL 用到的那些源）：
/// ・Modrinth  —— 社区资源搜索 / 版本文件（https://api.modrinth.com/v2）
/// ・Fabric    —— 加载器版本与 profile（https://meta.fabricmc.net/v2）
/// ・BMCLAPI   —— Forge 构建列表与安装器（国内镜像，PCL 同款）
/// </summary>
public static class RemoteApis
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        // optifine.net 会拦非浏览器 UA，这里统一用常见浏览器标识（PCL 也是这么做的）
        c.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 " +
            "(KHTML, like Gecko) Chrome/124.0 Safari/537.36");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/json, text/html, */*");
        return c;
    }

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static long Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;

    private static IReadOnlyList<string> StrArray(JsonElement e, string name)
    {
        var list = new List<string>();
        if (e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array)
            foreach (var x in v.EnumerateArray())
            {
                var s = x.ValueKind == JsonValueKind.String ? x.GetString() : null;
                if (!string.IsNullOrWhiteSpace(s)) list.Add(s!);
            }
        return list;
    }

    public static async Task<string> GetStringAsync(string url, CancellationToken ct = default)
    {
        using var resp = await Http.GetAsync(url, ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStringAsync(ct);
    }

    /// <summary>
    /// 下载到本地文件，回调 0~100 的进度。
    /// 先写 <c>dest.part</c>，成功后才改名：中途失败/取消不会在最终路径留下半个文件
    /// （否则后续「文件已存在就跳过下载」的逻辑会把残缺文件当成品用）。
    /// </summary>
    public static async Task DownloadFileAsync(string url, string dest, IProgress<double>? progress,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        var part = dest + ".part";

        try
        {
            using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();
            var total = resp.Content.Headers.ContentLength ?? 0;
            await using var src = await resp.Content.ReadAsStreamAsync(ct);
            await using (var dst = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[81920];
                long read = 0;
                int n;
                while ((n = await src.ReadAsync(buffer, ct)) > 0)
                {
                    await dst.WriteAsync(buffer.AsMemory(0, n), ct);
                    read += n;
                    if (total > 0) progress?.Report(read * 100.0 / total);
                }
            }

            File.Move(part, dest, overwrite: true);
            progress?.Report(100);
        }
        catch
        {
            try
            {
                if (File.Exists(part)) File.Delete(part);
            }
            catch
            {
                // 清理失败无所谓
            }

            throw;
        }
    }

    // ============================ Modrinth ============================

    /// <summary>
    /// 社区资源搜索（8.2.4）：projectType 取 mod / modpack / resourcepack / shader / datapack。
    /// 支持加载器、分类、游戏版本多维筛选，排序与分页；旧调用保持兼容（loader/category/index/offset 都有默认值）。
    /// </summary>
    public static async Task<IReadOnlyList<ModProject>> ModrinthSearchAsync(string projectType, string query,
        string? gameVersion, int limit = 30, string? loader = null, string? category = null,
        string index = "relevance", int offset = 0, CancellationToken ct = default)
    {
        var facets = new List<string> { $"[\"project_type:{projectType}\"]" };
        if (!string.IsNullOrWhiteSpace(gameVersion)) facets.Add($"[\"versions:{gameVersion}\"]");
        if (!string.IsNullOrWhiteSpace(loader)) facets.Add($"[\"categories:{loader}\"]");
        if (!string.IsNullOrWhiteSpace(category)) facets.Add($"[\"categories:{category}\"]");

        var url = $"https://api.modrinth.com/v2/search?index={Uri.EscapeDataString(index)}" +
                  $"&limit={limit}&offset={offset}&query={Uri.EscapeDataString(query ?? "")}" +
                  $"&facets={Uri.EscapeDataString("[" + string.Join(",", facets) + "]")}";

        var body = await GetStringAsync(url, ct);
        var list = new List<ModProject>();
        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("hits", out var hits)) return list;
        foreach (var h in hits.EnumerateArray())
        {
            list.Add(new ModProject(
                Str(h, "project_id"),
                Str(h, "slug"),
                Str(h, "title"),
                Str(h, "description"),
                Num(h, "downloads"),
                Str(h, "icon_url"),
                Str(h, "author"))
            {
                Categories = StrArray(h, "categories"),
                Updated = Str(h, "date_modified"),
                Color = h.TryGetProperty("color", out var c) && c.ValueKind == JsonValueKind.Number
                    ? c.GetInt32() : 0
            });
        }

        return list;
    }

    /// <summary>8.2.1：项目详情（简介正文、分类、图集、来源链接）。</summary>
    public static async Task<ModProjectDetail> ModrinthProjectAsync(string projectId, CancellationToken ct = default)
    {
        var body = await GetStringAsync(
            $"https://api.modrinth.com/v2/project/{Uri.EscapeDataString(projectId)}", ct);
        using var doc = JsonDocument.Parse(body);
        var e = doc.RootElement;

        var gallery = new List<ModGalleryImage>();
        if (e.TryGetProperty("gallery", out var g) && g.ValueKind == JsonValueKind.Array)
            foreach (var x in g.EnumerateArray())
                gallery.Add(new ModGalleryImage(Str(x, "url"), Str(x, "title"), Str(x, "description")));

        var categories = new List<string>(StrArray(e, "categories"));
        foreach (var c in StrArray(e, "additional_categories"))
            if (!categories.Contains(c)) categories.Add(c);

        return new ModProjectDetail(
            Str(e, "id"), Str(e, "slug"), Str(e, "title"), Str(e, "description"), Str(e, "body"),
            Str(e, "author"), Num(e, "downloads"), Str(e, "icon_url"),
            Str(e, "updated"), Str(e, "published"), categories, gallery,
            Str(e, "client_side"), Str(e, "server_side"), Str(e, "source_url"), Str(e, "issues_url"));
    }

    /// <summary>8.2.1：版本列表（文件、依赖、支持的游戏版本与加载器）。</summary>
    public static async Task<IReadOnlyList<ModVersion>> ModrinthVersionsAsync(string projectId,
        string? gameVersion = null, string? loader = null, CancellationToken ct = default)
    {
        var url = $"https://api.modrinth.com/v2/project/{Uri.EscapeDataString(projectId)}/version";
        var q = new List<string>();
        if (!string.IsNullOrWhiteSpace(gameVersion))
            q.Add("game_versions=" + Uri.EscapeDataString($"[\"{gameVersion}\"]"));
        if (!string.IsNullOrWhiteSpace(loader))
            q.Add("loaders=" + Uri.EscapeDataString($"[\"{loader}\"]"));
        if (q.Count > 0) url += "?" + string.Join("&", q);

        var body = await GetStringAsync(url, ct);
        var list = new List<ModVersion>();
        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;

        foreach (var v in doc.RootElement.EnumerateArray())
        {
            var files = new List<ModFile>();
            if (v.TryGetProperty("files", out var fs) && fs.ValueKind == JsonValueKind.Array)
                foreach (var f in fs.EnumerateArray())
                {
                    var primary = f.TryGetProperty("primary", out var p) && p.ValueKind == JsonValueKind.True;
                    var file = new ModFile(Str(f, "filename"), Str(f, "url"), Num(f, "size"),
                        Str(v, "version_number"), string.Join("/", StrArray(v, "loaders")));
                    if (primary) files.Insert(0, file);
                    else files.Add(file);
                }

            var deps = new List<ModDependency>();
            if (v.TryGetProperty("dependencies", out var ds) && ds.ValueKind == JsonValueKind.Array)
                foreach (var d in ds.EnumerateArray())
                    deps.Add(new ModDependency(Str(d, "project_id"), Str(d, "version_id"),
                        Str(d, "dependency_type")));

            list.Add(new ModVersion(
                Str(v, "id"), Str(v, "name"), Str(v, "version_number"), Str(v, "changelog"),
                Str(v, "date_published"), Str(v, "version_type"),
                StrArray(v, "game_versions"), StrArray(v, "loaders"), files, deps));
        }

        return list;
    }

    /// <summary>把 Markdown 简介压成可读纯文本（详情页不引 Markdown 渲染器）。</summary>
    public static string PlainText(string markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return "";
        var s = markdown.Replace("\r\n", "\n");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"!\[[^\]]*\]\([^)]*\)", "");   // 图片
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\[([^\]]+)\]\([^)]*\)", "$1"); // 链接
        s = System.Text.RegularExpressions.Regex.Replace(s, @"(?m)^#{1,6}\s*", "");          // 标题
        s = System.Text.RegularExpressions.Regex.Replace(s, @"(?m)^\s*[-*+]\s+", "· ");      // 列表
        s = s.Replace("**", "").Replace("__", "").Replace("`", "").Replace(">", "");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\n{3,}", "\n\n");
        return s.Trim();
    }

    /// <summary>取项目下与游戏版本/加载器匹配的版本文件，主文件排在前面。</summary>
    public static async Task<IReadOnlyList<ModFile>> ModrinthFilesAsync(string projectId, string? gameVersion,
        string? loader, CancellationToken ct = default)
    {
        var url = $"https://api.modrinth.com/v2/project/{Uri.EscapeDataString(projectId)}/version";
        var q = new List<string>();
        if (!string.IsNullOrWhiteSpace(gameVersion))
            q.Add("game_versions=" + Uri.EscapeDataString($"[\"{gameVersion}\"]"));
        if (!string.IsNullOrWhiteSpace(loader))
            q.Add("loaders=" + Uri.EscapeDataString($"[\"{loader}\"]"));
        if (q.Count > 0) url += "?" + string.Join("&", q);

        var body = await GetStringAsync(url, ct);
        var primaries = new List<ModFile>();
        var others = new List<ModFile>();
        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return primaries;

        foreach (var ver in doc.RootElement.EnumerateArray())
        {
            if (!ver.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array) continue;

            var versionName = Str(ver, "version_number");
            var loaders = ver.TryGetProperty("loaders", out var ld) && ld.ValueKind == JsonValueKind.Array
                ? string.Join("/", System.Linq.Enumerable.Select(ld.EnumerateArray(), x => x.GetString() ?? ""))
                : "";

            foreach (var f in files.EnumerateArray())
            {
                var primary = f.TryGetProperty("primary", out var p) && p.ValueKind == JsonValueKind.True;
                var file = new ModFile(
                    Str(f, "filename"),
                    Str(f, "url"),
                    f.TryGetProperty("size", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt64() : 0,
                    versionName,
                    loaders);
                // 保持接口返回的先后顺序（Modrinth 是新到旧），不能 Insert(0) 把顺序倒过来，
                // 否则取 FirstOrDefault 会装到最老的那个版本。
                if (primary) primaries.Add(file);
                else others.Add(file);
            }
        }

        primaries.AddRange(others);
        return primaries;
    }

    // ============================ Fabric / Legacy Fabric ============================

    /// <summary>Fabric 加载器版本列表（越新越前）。</summary>
    public static Task<IReadOnlyList<LoaderBuild>> FabricLoadersAsync(string mcVersion,
        CancellationToken ct = default)
        => QuiltLikeLoadersAsync("https://meta.fabricmc.net", mcVersion, ct);

    /// <summary>Legacy Fabric：1.13 及更早版本用的社区分支，接口与 Fabric 完全同构。</summary>
    public static Task<IReadOnlyList<LoaderBuild>> LegacyFabricLoadersAsync(string mcVersion,
        CancellationToken ct = default)
        => QuiltLikeLoadersAsync("https://meta.legacyfabric.net", mcVersion, ct);

    /// <summary>Fabric / Legacy Fabric 共用：meta 站的 /v2/versions/loader/{mc} 结构一致。</summary>
    private static async Task<IReadOnlyList<LoaderBuild>> QuiltLikeLoadersAsync(string host, string mcVersion,
        CancellationToken ct)
    {
        var body = await GetStringAsync($"{host}/v2/versions/loader/{mcVersion}", ct);
        var list = new List<LoaderBuild>();
        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;

        foreach (var e in doc.RootElement.EnumerateArray())
        {
            if (!e.TryGetProperty("loader", out var loader)) continue;
            var ver = Str(loader, "version");
            var stable = loader.TryGetProperty("stable", out var st) && st.ValueKind == JsonValueKind.True;
            list.Add(new LoaderBuild(ver, ver, stable ? "稳定" : "测试"));
        }

        // 稳定版放前面；同组里按版本号数值倒序（字符串序会把 0.15.9 排到 0.15.11 前面）
        list.Sort((a, b) =>
        {
            var sa = a.Note == "稳定" ? 0 : 1;
            var sb = b.Note == "稳定" ? 0 : 1;
            return sa != sb ? sa - sb : CompareVersion(b.Id, a.Id);
        });
        return list;
    }

    /// <summary>写入 Fabric 的版本 JSON（inheritsFrom 原版），返回版本 id。</summary>
    public static Task<string> FabricInstallAsync(string mcVersion, string loaderVersion, string gameRoot,
        CancellationToken ct = default)
        => ProfileInstallAsync("https://meta.fabricmc.net", "fabric-loader", mcVersion, loaderVersion,
            gameRoot, ct);

    /// <summary>写入 Legacy Fabric 的版本 JSON。id 加 legacy- 前缀，避免和 Fabric 撞名。</summary>
    public static Task<string> LegacyFabricInstallAsync(string mcVersion, string loaderVersion, string gameRoot,
        CancellationToken ct = default)
        => ProfileInstallAsync("https://meta.legacyfabric.net", "legacy-fabric-loader", mcVersion,
            loaderVersion, gameRoot, ct);

    /// <summary>
    /// 拉取 meta 站的 profile JSON 落成版本文件。返回的 JSON 自带 id，
    /// 这里按 prefix 重写一次，保证同名加载器的不同分支不会写到同一个目录。
    /// </summary>
    private static async Task<string> ProfileInstallAsync(string host, string idPrefix, string mcVersion,
        string loaderVersion, string gameRoot, CancellationToken ct)
    {
        var url = $"{host}/v2/versions/loader/{mcVersion}/{loaderVersion}/profile/json";
        var json = await GetStringAsync(url, ct);

        var id = $"{idPrefix}-{loaderVersion}-{mcVersion}";
        var dir = Path.Combine(gameRoot, "versions", id);
        Directory.CreateDirectory(dir);

        // profile 里的 id 是上游默认值（fabric-loader-…），改成我们要用的目录名
        var node = System.Text.Json.Nodes.JsonNode.Parse(json);
        if (node is System.Text.Json.Nodes.JsonObject obj) obj["id"] = id;

        await File.WriteAllTextAsync(Path.Combine(dir, id + ".json"),
            node?.ToJsonString() ?? json, ct);
        return id;
    }

    // ============================ NeoForge ============================

    /// <summary>NeoForge 构建列表（BMCLAPI）。version 是 21.1.1 这种，rawVersion 带 MC 前缀。</summary>
    public static async Task<IReadOnlyList<LoaderBuild>> NeoForgeBuildsAsync(string mcVersion,
        CancellationToken ct = default)
    {
        var body = await GetStringAsync($"https://bmclapi2.bangbang93.com/neoforge/list/{mcVersion}", ct);
        var list = new List<LoaderBuild>();
        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;

        foreach (var e in doc.RootElement.EnumerateArray())
        {
            var ver = Str(e, "version");
            if (string.IsNullOrEmpty(ver)) continue;
            var raw = Str(e, "rawVersion");
            list.Add(new LoaderBuild($"NeoForge {ver}", ver, "安装器", raw.Length > 0 ? raw : ver));
        }

        list.Sort((a, b) => CompareVersion(b.Id, a.Id));
        return list;
    }

    /// <summary>
    /// NeoForge 安装器地址。rawVersion 有两种形态：
    /// ・1.21+：<c>neoforge-21.1.265</c> → net/neoforged/neoforge/21.1.265/
    /// ・1.20.1：<c>1.20.1-forge-47.1.84</c> → net/neoforged/forge/1.20.1-47.1.84/
    /// </summary>
    public static string[] NeoForgeInstallerUrls(string rawVersion)
    {
        string group, artifact;
        if (rawVersion.StartsWith("neoforge-", StringComparison.OrdinalIgnoreCase))
        {
            group = "neoforge";
            artifact = rawVersion["neoforge-".Length..];
        }
        else
        {
            // 1.20.1 的分支挂在 forge 这个 artifact 下，版本号是 {mc}-{forge}
            group = "forge";
            artifact = rawVersion.Replace("-forge-", "-", StringComparison.OrdinalIgnoreCase);
        }

        var file = $"{group}-{artifact}-installer.jar";
        var path = $"net/neoforged/{group}/{artifact}/{file}";

        return
        [
            $"https://bmclapi2.bangbang93.com/maven/{path}",
            $"https://maven.neoforged.net/releases/{path}"
        ];
    }

    // ============================ Forge ============================

    /// <summary>Forge 构建列表（BMCLAPI，与 PCL 同源）。</summary>
    public static async Task<IReadOnlyList<LoaderBuild>> ForgeBuildsAsync(string mcVersion,
        CancellationToken ct = default)
    {
        var body = await GetStringAsync($"https://bmclapi2.bangbang93.com/forge/minecraft/{mcVersion}", ct);
        var list = new List<LoaderBuild>();
        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;

        foreach (var e in doc.RootElement.EnumerateArray())
        {
            var ver = Str(e, "version");
            if (string.IsNullOrEmpty(ver)) continue;
            var branch = Str(e, "branch");
            list.Add(new LoaderBuild($"Forge {ver}", ver, string.IsNullOrEmpty(branch) ? "推荐" : branch));
        }

        // BMCLAPI 返回顺序不固定，按 x.y.z 数字倒序排（新版本在前）
        list.Sort((a, b) => CompareVersion(b.Id, a.Id));
        return list;
    }

    /// <summary>Forge 官方安装器的下载地址（BMCLAPI 镜像，失败回退官方 maven）。</summary>
    public static string[] ForgeInstallerUrls(string mcVersion, string forgeVersion)
    {
        var file = $"forge-{mcVersion}-{forgeVersion}-installer.jar";
        return
        [
            $"https://bmclapi2.bangbang93.com/maven/net/minecraftforge/forge/{mcVersion}-{forgeVersion}/{file}",
            $"https://maven.minecraftforge.net/net/minecraftforge/forge/{mcVersion}-{forgeVersion}/{file}"
        ];
    }

    private static int CompareVersion(string a, string b)
    {
        var pa = a.Split('.');
        var pb = b.Split('.');
        for (var i = 0; i < Math.Max(pa.Length, pb.Length); i++)
        {
            var na = i < pa.Length && int.TryParse(pa[i], out var x) ? x : 0;
            var nb = i < pb.Length && int.TryParse(pb[i], out var y) ? y : 0;
            if (na != nb) return na < nb ? -1 : 1;
        }

        return 0;
    }

    // ============================ OptiFine ============================

    /// <summary>OptiFine 版本列表（BMCLAPI）。Id 为文件名，Extra 为 <c>type|patch</c>。</summary>
    public static async Task<IReadOnlyList<LoaderBuild>> OptifineBuildsAsync(string mcVersion,
        CancellationToken ct = default)
    {
        var body = await GetStringAsync($"https://bmclapi2.bangbang93.com/optifine/{mcVersion}", ct);
        var list = new List<LoaderBuild>();
        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;

        foreach (var e in doc.RootElement.EnumerateArray())
        {
            var file = Str(e, "filename");
            if (string.IsNullOrEmpty(file)) continue;
            var type = Str(e, "type");
            var patch = Str(e, "patch");
            list.Add(new LoaderBuild($"{type} {patch}".Trim(), file,
                file.Contains("preview") ? "预览版" : "正式版", $"{type}|{patch}"));
        }

        return list;
    }

    /// <summary>
    /// 下载 OptiFine 安装器。走官方两步跳转（PCL 同款）：
    /// adloadx 页面里抓带 token 的 downloadx 链接，再取真正的 jar。
    /// 失败时回退 BMCLAPI 的 maven 镜像。
    /// </summary>
    public static async Task OptifineDownloadAsync(string mcVersion, string type, string patch, string fileName,
        string dest, IProgress<double>? progress, CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);

        var errors = new List<string>();
        try
        {
            var page = await GetStringAsync(
                $"https://optifine.net/adloadx?f={Uri.EscapeDataString(fileName)}", ct);
            var m = System.Text.RegularExpressions.Regex.Match(page, @"downloadx\?f=[^""']+");
            if (!m.Success) throw new InvalidOperationException("adloadx 页面里没找到下载链接");

            await DownloadFileAsync("https://optifine.net/" + m.Value, dest, progress, ct);
            if (await LooksLikeZipAsync(dest, ct)) return;
            errors.Add("官方跳转下载到的不是 jar");
        }
        catch (Exception ex)
        {
            errors.Add("官方源：" + ex.Message);
        }

        // 回退：BMCLAPI maven 镜像（com.optifine:{mc}:{fileName}）
        try
        {
            var mirror = $"https://bmclapi2.bangbang93.com/maven/com/optifine/{mcVersion}/" +
                         Uri.EscapeDataString(fileName);
            await DownloadFileAsync(mirror, dest, progress, ct);
            if (await LooksLikeZipAsync(dest, ct)) return;
            errors.Add("BMCLAPI 镜像返回的不是 jar");
        }
        catch (Exception ex)
        {
            errors.Add("BMCLAPI 镜像：" + ex.Message);
        }

        throw new InvalidOperationException("OptiFine 下载失败（" + string.Join("；", errors) + "）");
    }

    /// <summary>文件头是不是 PK（zip/jar），防止把 HTML 错误页当成 jar 用。</summary>
    private static async Task<bool> LooksLikeZipAsync(string path, CancellationToken ct)
    {
        try
        {
            await using var fs = File.OpenRead(path);
            var buf = new byte[2];
            var n = await fs.ReadAsync(buf, ct);
            return n == 2 && buf[0] == 0x50 && buf[1] == 0x4B;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// OptiFine 的版本 id 规则：<c>{mc}-OptiFine_{type}_{patch}</c>，
    /// 例如 <c>1.20.1-OptiFine_HD_U_I6</c>。
    /// </summary>
    public static string OptifineVersionId(string mcVersion, string type, string patch)
    {
        // patch 里可能自带 type 前缀（BMCLAPI 对预览版返回 "HD_U_I5" 这种）
        var edition = patch.StartsWith(type, StringComparison.OrdinalIgnoreCase) ? patch : $"{type}_{patch}";
        return $"{mcVersion}-OptiFine_{edition}";
    }
}
