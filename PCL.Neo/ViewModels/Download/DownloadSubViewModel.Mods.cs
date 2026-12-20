using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using PCL.Neo.Messages;
using PCL.Neo.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PCL.Neo.ViewModels.Download;

/// <summary>
/// 搜索结果里的一张「模组卡片」（8.2.2）。
/// 包一层 ViewModel 是为了让图片能异步回填：ModProject 是不可变 record，
/// 绑定不到加载完成后才有的 Bitmap。
/// </summary>
public sealed partial class ModProjectCard : ObservableObject
{
    public ModProject Data { get; }

    public string Id => Data.Id;
    public string Title => Data.Title;
    public string Description => Data.Description;
    public string Author => Data.Author;
    public string DownloadsText => Data.DownloadsText;
    public string CategoriesText => Data.CategoriesText;
    public string UpdatedText => Data.UpdatedText;

    [ObservableProperty] private Bitmap? _icon;

    /// <summary>是否已收藏（星标）。</summary>
    [ObservableProperty] private bool _isFavorite;

    public ModProjectCard(ModProject data)
    {
        Data = data;
        IsFavorite = ModFavoritesService.IsFavorite(data.Id);
    }

    /// <summary>星标字符：已收藏实心，未收藏空心。</summary>
    public string FavoriteGlyph => IsFavorite ? "★" : "☆";

    partial void OnIsFavoriteChanged(bool value) => OnPropertyChanged(nameof(FavoriteGlyph));

    /// <summary>切换收藏；卡片自己更新星标，VM 侧无需刷新列表。</summary>
    [RelayCommand]
    private void ToggleFavorite()
    {
        IsFavorite = ModFavoritesService.Toggle(Data.Id);
    }

    /// <summary>异步取图标；失败就保持 null，界面显示占位色块。</summary>
    public async Task LoadIconAsync()
    {
        var bmp = await ModImageCache.GetAsync(Data.IconUrl);
        if (bmp is not null) await Dispatcher.UIThread.InvokeAsync(() => Icon = bmp);
    }
}

/// <summary>详情页图集里的一张图。</summary>
public sealed partial class ModGalleryCard : ObservableObject
{
    public string Title { get; }
    public string Description { get; }

    [ObservableProperty] private Bitmap? _image;

    public ModGalleryCard(ModGalleryImage data)
    {
        Title = data.Title;
        Description = data.Description;
        _ = LoadAsync(data.Url);
    }

    private async Task LoadAsync(string url)
    {
        var bmp = await ModImageCache.GetAsync(url);
        if (bmp is not null) await Dispatcher.UIThread.InvokeAsync(() => Image = bmp);
    }
}

/// <summary>本地 mods 目录里的一项（带删除二次确认状态）。</summary>
public sealed partial class LocalModEntry : ObservableObject
{
    public LocalModItem Data { get; }

    [ObservableProperty] private bool _isConfirming;

    public LocalModEntry(LocalModItem data) => Data = data;
}

public partial class DownloadSubViewModel
{
    // ---------------- 8.2.4 搜索筛选 ----------------

    /// <summary>排序方式（Modrinth /search 的 index 参数）。</summary>
    public string[] SortLabels { get; } = ["相关度", "下载量", "最近更新", "新上架"];
    private static readonly string[] SortValues = ["relevance", "downloads", "updated", "newest"];

    /// <summary>常用分类；空串表示不筛选。Modrinth 的分类标签不止这些，但覆盖绝大多数场景。</summary>
    public string[] CategoryLabels { get; } =
        ["全部分类", "性能优化", "冒险", "世界生成", "科技", "魔法", "实用", "装饰", "库"];

    private static readonly string[] CategoryValues =
        ["", "optimization", "adventure", "worldgen", "technology", "magic", "utility", "decoration", "library"];

    [ObservableProperty] private int _sortIndex;
    [ObservableProperty] private int _categoryIndex;
    [ObservableProperty] private bool _hasMore;

    private int _offset;
    private const int PageSize = 30;

    private string SortValue => SortValues[Math.Clamp(SortIndex, 0, SortValues.Length - 1)];
    private string CategoryValue => CategoryValues[Math.Clamp(CategoryIndex, 0, CategoryValues.Length - 1)];

    partial void OnSortIndexChanged(int value) => _ = SearchResourcesAsync();
    partial void OnCategoryIndexChanged(int value) => _ = SearchResourcesAsync();

    /// <summary>滚动到底时继续取下一页，追加到现有列表。</summary>
    [RelayCommand]
    private async Task LoadMoreAsync()
    {
        if (!ShowResourceList || IsLoading || !HasMore) return;
        await RunSearchAsync(append: true);
    }

    // ---------------- 8.2.3 详情页 ----------------

    [ObservableProperty] private bool _showModDetail;
    [ObservableProperty] private bool _isDetailLoading;
    [ObservableProperty] private string _detailStatus = "";
    [ObservableProperty] private string _detailTitle = "";
    [ObservableProperty] private string _detailSubTitle = "";
    [ObservableProperty] private string _detailBody = "";
    [ObservableProperty] private string _detailMeta = "";
    [ObservableProperty] private string _detailCategories = "";
    [ObservableProperty] private string _detailDependencies = "";
    [ObservableProperty] private string _detailVersionHint = "";
    [ObservableProperty] private string _detailFilesTitle = "";
    [ObservableProperty] private Bitmap? _detailIcon;
    [ObservableProperty] private ModVersion? _selectedDetailVersion;
    [ObservableProperty] private bool _detailVersionMismatch;

    private ModProjectCard? _detailProject;
    private readonly Stack<ModProjectCard> _detailHistory = new();

    public void AttachBackHandler() => WeakReferenceMessenger.Default.Register<BackRequestMessage>(this,
        static (r, m) => ((DownloadSubViewModel)r).HandleBackRequest(m));

    public void DetachBackHandler() => WeakReferenceMessenger.Default.Unregister<BackRequestMessage>(this);

    private void HandleBackRequest(BackRequestMessage m)
    {
        if (!ShowModDetail) return;
        m.Handled = true;
        BackFromDetail();
    }

    /// <summary>依赖跳转后先回上一个项目，历史空了才回列表。</summary>
    [RelayCommand]
    private void BackFromDetail()
    {
        if (_detailHistory.Count > 0)
        {
            _ = ShowDetailCoreAsync(_detailHistory.Pop());
            return;
        }
        CloseModDetail();
    }

    public ObservableCollection<ModGalleryCard> DetailGallery { get; } = [];
    public ObservableCollection<ModVersion> DetailVersions { get; } = [];

    /// <summary>当前所选版本里的文件（8.2.3 文件列表）。</summary>
    public ObservableCollection<ModFile> DetailFiles { get; } = [];

    /// <summary>当前版本必需的依赖，点一下就能跳回去搜索（8.2.5 一键跳转）。</summary>
    public ObservableCollection<ModDependency> DetailRequiredDeps { get; } = [];

    /// <summary>点列表项右侧「详情」打开详情页；已在详情里时把当前项目压进返回历史。</summary>
    [RelayCommand]
    private async Task OpenModDetailAsync(ModProjectCard? card)
    {
        var proj = card ?? SelectedProject;
        if (proj is null)
        {
            ResourceStatus = "请先在列表里选一个项目";
            return;
        }

        if (ShowModDetail && _detailProject is not null && !ReferenceEquals(_detailProject, proj))
            _detailHistory.Push(_detailProject);

        await ShowDetailCoreAsync(proj);
    }

    private async Task ShowDetailCoreAsync(ModProjectCard proj)
    {
        _detailProject = proj;
        ShowModDetail = true;
        IsDetailLoading = true;
        DetailStatus = "正在读取详情…";
        DetailTitle = proj.Title;
        DetailSubTitle = $"by {proj.Author} · {proj.DownloadsText}";
        DetailBody = "";
        DetailMeta = "";
        DetailCategories = "";
        DetailDependencies = "";
        DetailFilesTitle = "";
        DetailIcon = proj.Icon;
        DetailGallery.Clear();
        DetailVersions.Clear();
        DetailFiles.Clear();
        DetailRequiredDeps.Clear();
        SelectedDetailVersion = null;
        DetailVersionMismatch = false;

        try
        {
            var detail = await RemoteApis.ModrinthProjectAsync(proj.Id);
            DetailTitle = detail.Title;
            DetailSubTitle = $"by {detail.Author} · {detail.DownloadsText}";
            DetailBody = string.IsNullOrWhiteSpace(RemoteApis.PlainText(detail.Body))
                ? detail.Description
                : RemoteApis.PlainText(detail.Body);
            DetailCategories = detail.Categories.Count > 0
                ? "分类：" + string.Join(" · ", detail.Categories)
                : "该项目没有标注分类";
            DetailMeta = $"{(string.IsNullOrWhiteSpace(detail.Updated) ? "" : "更新于 " + SafeDate(detail.Updated) + "　·　")}" +
                         $"客户端 {SideText(detail.ClientSide)}　·　服务端 {SideText(detail.ServerSide)}";

            var bmp = await ModImageCache.GetAsync(detail.IconUrl);
            if (bmp is not null) DetailIcon = bmp;

            foreach (var g in detail.Gallery.Take(6)) DetailGallery.Add(new ModGalleryCard(g));

            var versions = await RemoteApis.ModrinthVersionsAsync(proj.Id,
                string.IsNullOrWhiteSpace(TargetGameVersion) ? null : TargetGameVersion,
                NeedsLoaderChoice ? ResourceLoader : null);
            if (versions.Count == 0)
                versions = await RemoteApis.ModrinthVersionsAsync(proj.Id); // 放宽限制再取一次

            foreach (var v in versions.Take(40)) DetailVersions.Add(v);
            SelectedDetailVersion = DetailVersions.FirstOrDefault();
            DetailStatus = versions.Count > 0
                ? $"找到 {versions.Count} 个可用版本，选一个就能装进 mods 文件夹。"
                : "这个项目暂时没有可下载的版本。";
            _log.Info($"Mod 详情 {proj.Title}：版本 {versions.Count} 个，图集 {detail.Gallery.Count} 张");
        }
        catch (Exception ex)
        {
            // 断网 / 限流时给明确错误态，不白屏
            DetailStatus = ""; UserNotice.Error($"详情加载失败：{ex.Message}（点「重试」再来一次）");
            _log.Warn($"Mod 详情加载失败 {proj.Title}：{ex.Message}");
        }
        finally
        {
            IsDetailLoading = false;
        }
    }

    [RelayCommand]
    private void RetryModDetail()
    {
        if (_detailProject is not null) _ = ShowDetailCoreAsync(_detailProject);
    }

    [RelayCommand]
    private void CloseModDetail()
    {
        ShowModDetail = false;
        _detailProject = null;
        _detailHistory.Clear();
        DetailGallery.Clear();
        DetailVersions.Clear();
        DetailFiles.Clear();
        DetailRequiredDeps.Clear();
        DetailFilesTitle = "";
    }

    partial void OnSelectedDetailVersionChanged(ModVersion? value)
    {
        DetailFiles.Clear();
        DetailRequiredDeps.Clear();
        if (value is null)
        {
            DetailDependencies = "";
            DetailVersionHint = "";
            DetailVersionMismatch = false;
            DetailFilesTitle = "";
            return;
        }

        foreach (var f in value.Files) DetailFiles.Add(f);
        DetailFilesTitle = DetailFiles.Count > 0
            ? $"这个版本里的 {DetailFiles.Count} 个文件"
            : "这个版本没有文件信息";

        var required = value.Dependencies.Where(d => d.Type == "required").ToList();
        foreach (var d in required) DetailRequiredDeps.Add(d);
        DetailDependencies = required.Count == 0
            ? "这个版本没有必需前置，放心装。"
            : $"必需前置 {required.Count} 个：" + string.Join("、", required.Select(d => d.ProjectId)) +
              "\n装之前确认它们也在 mods 文件夹里，缺了进游戏会直接崩。";

        var mc = TargetGameVersion.Trim();
        var mismatchMc = !string.IsNullOrWhiteSpace(mc) && value.GameVersions.Count > 0 &&
                         !value.GameVersions.Contains(mc);
        var mismatchLoader = NeedsLoaderChoice && value.Loaders.Count > 0 &&
                             !value.Loaders.Contains(ResourceLoader);
        DetailVersionMismatch = mismatchMc || mismatchLoader;
        DetailVersionHint = DetailVersionMismatch
            ? $"⚠ 版本对不上：本版支持 {value.GameVersionsText} / {value.LoadersText}，当前筛选是 {mc} / {ResourceLoaderHint}。建议换一个版本再装。"
            : $"支持 {value.GameVersionsText} · {value.LoadersText}，和当前设置匹配。";
    }

    /// <summary>直接打开前置的详情页，返回按钮 / ESC 能回到原项目。</summary>
    [RelayCommand]
    private async Task SearchDependencyAsync(string? projectId)
    {
        if (string.IsNullOrWhiteSpace(projectId)) return;
        try
        {
            var p = await RemoteApis.ModrinthProjectAsync(projectId);
            var card = new ModProjectCard(new ModProject(
                p.Id, p.Slug, p.Title, p.Description, p.Downloads, p.IconUrl, p.Author));
            await OpenModDetailAsync(card);
        }
        catch (Exception ex)
        {
            DetailStatus = ""; UserNotice.Error($"查这个前置失败了：{ex.Message}");
        }
    }

    /// <summary>
    /// 8.2.5：把选定版本的主文件下载进 mods/。版本不匹配时第一次点会拦住，
    /// 再点「仍然安装」才放行（force=true）。
    /// </summary>
    [RelayCommand]
    private void InstallModVersion(string? forceText)
    {
        var force = bool.TryParse(forceText, out var f) && f;
        var version = SelectedDetailVersion;
        if (version is null || _detailProject is null)
        {
            DetailStatus = "请先选一个版本";
            return;
        }

        if (DetailVersionMismatch && !force)
        {
            DetailStatus = ""; UserNotice.Warn("版本不匹配：换一个版本，或点「仍然安装」");
            return;
        }

        var file = version.Files.FirstOrDefault();
        if (file is null || string.IsNullOrWhiteSpace(file.Url))
        {
            DetailStatus = "这个版本没有可下载的文件";
            return;
        }

        var fileName = Path.GetFileName(file.FileName);
        if (string.IsNullOrWhiteSpace(fileName) || fileName != file.FileName ||
            !fileName.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
        {
            DetailStatus = ""; UserNotice.Error($"文件名不合法，已拒绝下载：{file.FileName}");
            return;
        }

        var title = _detailProject.Title;
        var url = file.Url;
        var size = file.Size;
        DetailStatus = $"已加入后台下载：{title} {version.VersionNumber}（可在「下载管理」看进度）";
        _downloadManager.Enqueue($"安装 Mod {title} {version.VersionNumber}", async (item, ct) =>
        {
            var onP = MakeProgressSink(item);
            var onS = MakeStatusSink(item);
            try
            {
                var dir = CurrentModsFolder;
                Directory.CreateDirectory(dir);
                var dest = Path.Combine(dir, fileName);
                onS($"正在下载 {fileName}…");
                await RemoteApis.DownloadFileAsync(url, dest, new Progress<double>(onP), ct);
                onP(100);
                onS($"已装进 mods/{fileName}（{(size > 0 ? new ModFile(fileName, "", size, "", "").SizeText : "完成")}）");
                _log.Info($"Mod 安装完成：{dest}");
            }
            catch (OperationCanceledException)
            {
                onS("已取消");
                throw;
            }
            catch (Exception ex)
            {
                onS("安装失败：" + ex.Message);
                throw;
            }
        });
        UpdateDownloadManagerStatus();
    }

    private static string SafeDate(string iso) => iso.Length >= 10 ? iso[..10] : iso;

    private static string SideText(string s) => s switch
    {
        "required" => "必需",
        "optional" => "可选",
        "unsupported" => "不支持",
        _ => "未标注"
    };

    // ---------------- 8.2.5 本地 Mod 管理 ----------------

    public ObservableCollection<LocalModEntry> LocalMods { get; } = [];

    [ObservableProperty] private string _localModStatus = "点「刷新」看看这个游戏目录里装了哪些 Mod。";
    [ObservableProperty] private LocalModEntry? _selectedLocalMod;

    /// <summary>
    /// 当前实例的 mods 目录：官方共享布局是 &lt;root&gt;/mods，版本隔离是 versions/&lt;id&gt;/mods，
    /// 多实例是 &lt;实例&gt;/.minecraft/mods。跟着首页选中的实例走，不会装错地方。
    /// </summary>
    private string CurrentModsFolder =>
        GameDirectoryResolver.Resolve(_settings.GameDirectory)
            .ModsDirectoryFor(_settings.LastVersionId);

    public string ModsFolder => CurrentModsFolder;

    [RelayCommand]
    private Task RefreshLocalModsAsync() => Task.Run(() =>
    {
        try
        {
            var list = LocalModService.ScanFolder(CurrentModsFolder);
            Dispatcher.UIThread.Post(() =>
            {
                LocalMods.Clear();
                foreach (var m in list) LocalMods.Add(new LocalModEntry(m));
                LocalModStatus = list.Count > 0
                    ? $"共 {list.Count} 个 Mod（启用 {list.Count(m => m.IsEnabled)} 个），总大小 {list.Sum(m => m.Size) / 1048576.0:F1} MB"
                    : "mods 文件夹里还是空的，去上面搜一个装吧。";
            });
        }
        catch (Exception ex)
        {
            Dispatcher.UIThread.Post(() => { LocalModStatus = ""; UserNotice.Error($"扫描失败：{ex.Message}"); });
        }
    });

    [RelayCommand]
    private void ToggleLocalMod(LocalModEntry? entry)
    {
        if (entry is null) return;
        try
        {
            LocalModService.SetEnabled(entry.Data, !entry.Data.IsEnabled);
            _log.Info($"Mod {(entry.Data.IsEnabled ? "禁用" : "启用")}：{entry.Data.FileName}");
            _ = RefreshLocalModsAsync();
        }
        catch (Exception ex)
        {
            LocalModStatus = ""; UserNotice.Error($"切换失败：{ex.Message}");
        }
    }

    [RelayCommand]
    private void RequestDeleteLocalMod(LocalModEntry? entry)
    {
        if (entry is null) return;
        foreach (var m in LocalMods) m.IsConfirming = false;
        entry.IsConfirming = true;
    }

    [RelayCommand]
    private void CancelDeleteLocalMod(LocalModEntry? entry)
    {
        if (entry is not null) entry.IsConfirming = false;
    }

    [RelayCommand]
    private void ConfirmDeleteLocalMod(LocalModEntry? entry)
    {
        if (entry is null) return;
        try
        {
            LocalModService.Delete(entry.Data);
            LocalMods.Remove(entry);
            LocalModStatus = $"已删除 {entry.Data.FileName}";
            _log.Info($"删除本地 Mod：{entry.Data.FileName}");
        }
        catch (Exception ex)
        {
            LocalModStatus = ""; UserNotice.Error($"删除失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 更新检查：本地 jar 里没有可靠的「远端项目 id」，无法自动比对版本。
    /// 按提纲降级为手动：把 Mod 名填进搜索框并跳到模组分类，让用户自己点最新版本。
    /// </summary>
    [RelayCommand]
    private void CheckLocalModUpdate(LocalModEntry? entry)
    {
        if (entry is null) return;
        LocalModStatus = "本地 jar 没记录 Modrinth 项目 id，没法自动比对版本；已按名字帮你搜出来，点开详情看最新版本吧。";
        ResourceQuery = entry.Data.Name;
        if (Category != 2) _session.Category = 2; // 走统一的分类切换路径，右侧会自动重搜
        else _ = SearchResourcesAsync();
    }

    [RelayCommand]
    private void OpenModsFolder()
    {
        try
        {
            Directory.CreateDirectory(ModsFolder);
            Process.Start(new ProcessStartInfo { FileName = ModsFolder, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            LocalModStatus = ""; UserNotice.Error($"打开文件夹失败：{ex.Message}");
        }
    }
}
