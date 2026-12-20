using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCL.Neo.Services;

namespace PCL.Neo.ViewModels.Download;

/// <summary>下载页右侧单条已安装版本（版本管理用）。</summary>
public sealed partial class InstalledVersionItem : ObservableObject
{
    public string Id { get; }

    public bool Ready { get; }

    /// <summary>删除目标：官方布局是 versions/&lt;id&gt;，多实例布局是实例根目录。</summary>
    public string TargetPath { get; }

    /// <summary>实例的 &lt;id&gt;.json 路径（重命名用）。</summary>
    public string VersionJson { get; }

    /// <summary>重命名确认态。</summary>
    [ObservableProperty] private bool _isRenaming;

    /// <summary>非确认态：显示正常操作按钮。</summary>
    public bool IsNormal => !IsConfirming && !IsRenaming;

    partial void OnIsConfirmingChanged(bool value) => OnPropertyChanged(nameof(IsNormal));
    partial void OnIsRenamingChanged(bool value) => OnPropertyChanged(nameof(IsNormal));

    public string LayoutLabel { get; }

    public string SubText => string.IsNullOrWhiteSpace(LayoutLabel)
        ? (Ready ? "可启动" : "缺少文件")
        : LayoutLabel + (Ready ? "" : " · 缺少文件");

    [ObservableProperty]
    private bool _isConfirming;

    public InstalledVersionItem(string id, bool ready, string targetPath = "", string layoutLabel = "",
        string versionJson = "")
    {
        Id = id;
        Ready = ready;
        TargetPath = targetPath;
        LayoutLabel = layoutLabel;
        VersionJson = versionJson;
    }
}

/// <summary>
/// 下载页右侧。三种形态（对应 PCL 的左栏三个分组）：
/// ・Minecraft   —— 原版版本列表 + 安装
/// ・社区资源     —— Modrinth 搜索 + 下载（模组 / 整合包 / 数据包 / 资源包 / 光影）
/// ・安装        —— 加载器（Fabric / Forge 已接，其余待接）
/// ・本地管理     —— 版本管理（删除已装游戏）/ 下载管理（后台下载队列）
/// </summary>
[SubViewModel(typeof(DownloadViewModel))]
public partial class DownloadSubViewModel : ViewModelBase
{
    private readonly DownloadSession _session;
    private readonly GameBackend _backend = new();
    private readonly LauncherSettings _settings;
    private readonly LogService _log;
    private readonly DownloadManager _downloadManager;
    private readonly StorageService _storage;

    private readonly ObservableCollection<ManifestVersion> _all = [];

    /// <summary>搜索序号：切换分类后旧请求的结果直接丢弃，避免状态文案卡在"正在搜索"。</summary>
    private int _searchSeq;
    private int _installerSeq;

    public ObservableCollection<ManifestVersion> Filtered { get; } = [];
    /// <summary>搜索结果整体替换（而非逐项 Add），避免结果入场时列表一条条重排。</summary>
    [ObservableProperty] private ObservableCollection<ModProjectCard> _projects = [];
    public ObservableCollection<LoaderBuild> LoaderBuilds { get; } = [];

    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private bool _onlyRelease = true;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isDownloading;
    [ObservableProperty] private string _status = "就绪";
    [ObservableProperty] private double _progress;
    [ObservableProperty] private ManifestVersion? _selectedVersion;
    [ObservableProperty] private int _category = 1;
    [ObservableProperty] private bool _useMirror;

    // ---------- 社区资源 ----------
    [ObservableProperty] private string _resourceQuery = "";
    [ObservableProperty] private ModProjectCard? _selectedProject;
    [ObservableProperty] private string _resourceStatus = "输入关键词搜索，或直接浏览热门内容";
    [ObservableProperty] private bool _showResourceLoading;
    [ObservableProperty] private PCL.Neo.Controls.MyLoading.LoadingState _resourceLoadingState;
    [ObservableProperty] private string _resourceLoadingText = "正在搜索";
    [ObservableProperty] private string _resourceLoader = "fabric";

    // ---------- 加载器 ----------
    [ObservableProperty] private string _targetGameVersion = "";
    [ObservableProperty] private LoaderBuild? _selectedBuild;
    [ObservableProperty] private string _loaderStatus = "选择要安装的版本后点「开始安装」";

    // ---------- 版本管理 ----------
    public ObservableCollection<InstalledVersionItem> InstalledVersions { get; } = [];

    /// <summary>重命名实例时输入的新名字。</summary>
    [ObservableProperty] private string _newVersionName = "";

    [ObservableProperty] private string _versionStatus = "点击「刷新」查看已安装版本";

    // ---------- 下载管理（后台下载队列） ----------
    public DownloadManager Downloads => _downloadManager;

    [ObservableProperty] private string _downloadManagerStatus = "后台下载会在这里显示进度，可随时取消或移除。";

    public string GameRoot { get; }

    /// <summary>模组可选的加载器（Modrinth 的 loaders 取值）。</summary>
    public string[] LoaderOptions { get; } = ["fabric", "quilt", "forge", "neoforge"];

    public DownloadSubViewModel(DownloadSession session, LauncherSettings settings, LogService log,
        DownloadManager downloadManager, StorageService storage)
    {
        _session = session;
        _settings = settings;
        _log = log;
        _downloadManager = downloadManager;
        _storage = storage;
        _category = session.Category;
        UseMirror = settings.UseMirror;

        GameRoot = settings.GameDirectory;
        // 目录不可写时不能让整页构造失败（导航会把异常吞掉，结果是一片空白）
        try
        {
            Directory.CreateDirectory(GameRoot);
        }
        catch (Exception ex)
        {
            Status = "游戏目录不可用：" + GameRoot;
            _log.Error($"游戏目录不可用：{GameRoot}（{ex.Message}）");
        }

        _session.CategoryChanged += OnSessionCategoryChanged;
        AttachBackHandler();

        IsActive = true;
        _ = RefreshAsync();
    }

    /// <summary>页面被换掉时解掉会话上的强引用订阅，避免旧实例继续发请求；同时关闭 Messenger 接收。</summary>
    public override void Dispose()
    {
        _session.CategoryChanged -= OnSessionCategoryChanged;
        DetachBackHandler();
        IsActive = false;
    }

    // ---------------- 形态判定 ----------------

    public bool ShowVersionList => Category == 1;

    /// <summary>模块化资源分类：2 模组 / 3 整合包 / 4 数据包 / 5 资源包 / 6 光影 / 7 世界 / 8 收藏。</summary>
    public bool IsResourceCategory => Category is >= 2 and <= 8;

    /// <summary>有 Modrinth 数据源的分类（世界没有；收藏走本地 ID 列表 + 项目详情接口）。</summary>
    public bool ShowResourceList => Category is >= 2 and <= 6 || Category == 8;

    public bool ShowVersionManager => Category == 18;

    public bool ShowDownloadManager => Category == 19;

    /// <summary>8.2.5：本地 Mod 管理（启用/禁用、删除、手动检查更新）。</summary>
    public bool ShowLocalMods => Category == 20;

    /// <summary>该分类还没有接实现，只显示说明卡（目前仅社区资源里未接的世界 / 收藏）。</summary>
    public bool ShowInfo => IsResourceCategory && !ShowResourceList;

    public string HeaderText => Category switch
    {
        1 or 9 => "Minecraft",
        2 => "模组",
        3 => "整合包",
        4 => "数据包",
        5 => "资源包",
        6 => "光影",
        7 => "世界",
        8 => "收藏",
        18 => "版本管理",
        19 => "下载管理",
        20 => "本地 Mod",
        _ => "下载"
    };

    /// <summary>搜索框提示语。</summary>
    public string SearchHint => Category switch
    {
        2 => "搜索模组…",
        3 => "搜索整合包…",
        4 => "搜索数据包…",
        5 => "搜索资源包…",
        6 => "搜索光影…",
        _ => "搜索…"
    };

    /// <summary>不支持的分类显示的说明。</summary>
    public string InfoText => Category switch
    {
        7 => "Modrinth 没有「世界」项目类型，这里先不接。\n世界存档可以直接把文件夹放进 saves 目录，启动器会自动识别。",
        _ => "该分类尚未接入。"
    };

    /// <summary>模组需要选加载器，其他资源不需要。</summary>
    public bool NeedsLoaderChoice => Category == 2;

    public string ResourceLoaderHint => ResourceLoader switch
    {
        "fabric" => "Fabric",
        "quilt" => "Quilt",
        "forge" => "Forge",
        "neoforge" => "NeoForge",
        _ => ResourceLoader
    };

    private void OnSessionCategoryChanged(int category)
    {
        Dispatcher.UIThread.Post(() =>
        {
            Category = category;
            OnPropertyChanged(nameof(ShowVersionList));
            OnPropertyChanged(nameof(IsResourceCategory));
            OnPropertyChanged(nameof(ShowResourceList));
            OnPropertyChanged(nameof(ShowVersionManager));
            OnPropertyChanged(nameof(ShowDownloadManager));
            OnPropertyChanged(nameof(ShowInfo));
            OnPropertyChanged(nameof(HeaderText));
            OnPropertyChanged(nameof(SearchHint));
            OnPropertyChanged(nameof(InfoText));
            OnPropertyChanged(nameof(NeedsLoaderChoice));
            OnPropertyChanged(nameof(ShowLocalMods));
            OnPropertyChanged(nameof(ShowModDetail));

            if (Category == 8) _ = LoadFavoritesAsync();
            else if (ShowResourceList) _ = SearchResourcesAsync();
            if (ShowVersionManager) _ = RefreshVersionsAsync();
            if (ShowDownloadManager) UpdateDownloadManagerStatus();
            if (ShowLocalMods) _ = RefreshLocalModsAsync();
        });
    }

    // ---------------- 原版 ----------------

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnOnlyReleaseChanged(bool value) => ApplyFilter();

    partial void OnSelectedVersionChanged(ManifestVersion? value)
    {
        if (value is not null) _session.SelectedVersionId = value.Id;
        // 换了版本，步骤二的加载器列表要跟着重取
        _ = LoadInstallerBuildsAsync();
    }

    private void ApplyFilter()
    {
        var q = SearchText.Trim();
        Filtered.Clear();
        foreach (var v in _all)
        {
            if (OnlyRelease && !v.IsRelease) continue;
            if (q.Length > 0 && !v.Id.Contains(q, StringComparison.OrdinalIgnoreCase)) continue;
            Filtered.Add(v);
        }
    }

    /// <summary>拉取版本清单（BMCLAPI 镜像 → 官方 Mojang 回退）。</summary>
    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsLoading) return;
        IsLoading = true;
        Status = "正在获取版本列表…";
        try
        {
            var list = await _backend.FetchManifestAsync(UseMirror);
            _all.Clear();
            foreach (var v in list.OrderByDescending(v => v.ReleaseTime, StringComparer.Ordinal))
                _all.Add(v);
            ApplyFilter();

            // 目标游戏版本默认取最新正式版（加载器安装要用）
            if (string.IsNullOrWhiteSpace(TargetGameVersion))
            {
                TargetGameVersion = _all.FirstOrDefault(v => v.IsRelease)?.Id ?? "";
                if (string.IsNullOrEmpty(TargetGameVersion) && _all.Count > 0)
                    TargetGameVersion = _all[0].Id;
            }

            Status = list.Count > 0 ? $"共 {list.Count} 个版本" : "获取版本列表失败";
            _log.Info($"版本清单 {list.Count} 条，过滤后 {Filtered.Count} 条，目标版本 {TargetGameVersion}");
        }
        catch (Exception ex)
        {
            Status = ""; UserNotice.Error($"获取版本列表失败：{ex.Message}");
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>调用 C++ 核心下载（aria2），返回是否成功。</summary>
    private async Task<bool> RunCoreDownloadAsync(string versionId, Action<double> onProgress, Action<string> onStatus,
        CancellationToken ct = default)
    {
        var progress = new Progress<DownloadProgress>(p => onProgress(p.Percent));
        // stderr 的进度/日志是从后台线程回传的，直接写绑定的属性会跨线程改 UI
        Action<string> status = m => Dispatcher.UIThread.Post(() => onStatus(m));

        return await _backend.DownloadAsync(versionId, _settings.GameDirectory, UseMirror, progress, status, ct);
    }

    // ---------------- 社区资源（Modrinth） ----------------

    private string ProjectType => Category switch
    {
        2 => "mod",
        3 => "modpack",
        4 => "datapack",
        5 => "resourcepack",
        6 => "shader",
        _ => "mod"
    };

    /// <summary>资源落到游戏目录的哪个子文件夹。</summary>
    private string TargetSubDirectory => Category switch
    {
        2 => "mods",
        3 => "modpacks",
        4 => "datapacks",
        5 => "resourcepacks",
        6 => "shaderpacks",
        _ => ""
    };

    partial void OnResourceQueryChanged(string value) => _ = SearchResourcesAsync();

    partial void OnResourceLoaderChanged(string value) => OnPropertyChanged(nameof(ResourceLoaderHint));

    /// <summary>
    /// 收藏夹：从本地保存的工程 ID 逐个查 Modrinth 项目详情，填充卡片列表。
    /// 某个项目查不到（已删除 / 网络失败）就跳过，不影响其余收藏。
    /// </summary>
    private async Task LoadFavoritesAsync()
    {
        var ids = ModFavoritesService.All;
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            Projects = [];
            SelectedProject = null;
            ShowModDetail = false;
            ShowResourceLoading = true;
            ResourceLoadingState = PCL.Neo.Controls.MyLoading.LoadingState.Loading;
            ResourceLoadingText = "正在加载收藏…";
            ResourceStatus = ids.Count == 0 ? "还没有收藏，点资源卡片上的星标即可加入" : "正在加载收藏…";
        });

        var seq = ++_searchSeq;
        var cards = new List<ModProjectCard>();
        foreach (var id in ids)
        {
            try
            {
                var detail = await RemoteApis.ModrinthProjectAsync(id);
                if (seq != _searchSeq) return;
                var proj = new ModProject(detail.Id, detail.Slug, detail.Title, detail.Description,
                    detail.Downloads, detail.IconUrl, detail.Author)
                {
                    Categories = detail.Categories,
                    Updated = detail.Updated
                };
                var card = new ModProjectCard(proj);
                cards.Add(card);
                _ = card.LoadIconAsync();
            }
            catch (Exception ex)
            {
                _log.Warn($"收藏项目 {id} 加载失败：{ex.Message}");
            }
        }

        if (seq != _searchSeq) return;
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            // 与搜索结果一致：全部就绪后一次性呈现，避免收藏一项项蹦出来
            Projects = new ObservableCollection<ModProjectCard>(cards);
            ShowResourceLoading = Projects.Count == 0;
            if (Projects.Count == 0 && ids.Count > 0)
            {
                ResourceLoadingState = PCL.Neo.Controls.MyLoading.LoadingState.Error;
                ResourceLoadingText = "收藏加载失败，可重试";
                UserNotice.Warn("收藏加载失败，可重新进入收藏页重试");
            }
            ResourceStatus = $"收藏 {Projects.Count} 个项目（在资源卡片点星标可收藏 / 取消）";
        });
    }

    /// <summary>搜索 / 加载下一页。8.2.4 的多维筛选与分页都从这里走。</summary>
    [RelayCommand]
    private async Task SearchResourcesAsync() => await RunSearchAsync(append: false);

    private async Task RunSearchAsync(bool append)
    {
        if (!ShowResourceList) return;
        if (append && (IsLoading || !HasMore)) return;

        var seq = append ? _searchSeq : ++_searchSeq;
        IsLoading = true;
        if (!append)
        {
            _offset = 0;
            HasMore = false;
            ResourceStatus = "正在搜索…";
            ShowResourceLoading = true;
            ResourceLoadingState = PCL.Neo.Controls.MyLoading.LoadingState.Loading;
            ResourceLoadingText = "正在搜索";
            // 先清空：否则请求返回前列表还是上个分类的内容，点下载会放进错误目录
            Projects = [];
            SelectedProject = null;
            ShowModDetail = false;
        }

        try
        {
            var list = await RemoteApis.ModrinthSearchAsync(ProjectType, ResourceQuery,
                string.IsNullOrWhiteSpace(TargetGameVersion) ? null : TargetGameVersion,
                PageSize, NeedsLoaderChoice ? ResourceLoader : null,
                CategoryValue, SortValue, _offset);
            if (seq != _searchSeq) return;

            // 一次性替换集合：逐项 Add 会让结果一条条淡入/重排，和入场动画叠加
            // 就是「半截卡片 + 文字滞后」的撕裂感。append 仍逐项追加（不重置滚动位置）。
            var cards = list.Select(p => new ModProjectCard(p)).ToList();
            if (append)
            {
                foreach (var card in cards) Projects.Add(card);
            }
            else
            {
                Projects = new ObservableCollection<ModProjectCard>(cards);
                SelectedProject = null; // 不再自动选中首项，选中态只来自用户点击
            }
            foreach (var card in cards) _ = card.LoadIconAsync();

            _offset += list.Count;
            HasMore = list.Count >= PageSize;
            ResourceStatus = Projects.Count > 0
                ? $"已显示 {Projects.Count} 个结果{(HasMore ? "（还能继续加载）" : "，到底了")}"
                : "没有结果（换个关键词，或放宽游戏版本 / 分类筛选）";
            if (!append)
            {
                ShowResourceLoading = Projects.Count == 0;
                if (Projects.Count == 0)
                {
                    ResourceLoadingState = PCL.Neo.Controls.MyLoading.LoadingState.Error;
                    ResourceLoadingText = "没搜到，换个词或放宽筛选";
                    UserNotice.Info("没有匹配的资源，换个词或放宽筛选");
                }
            }
            _log.Info($"Modrinth 搜索 {ProjectType} q='{ResourceQuery}' sort={SortValue} " +
                      $"cat='{CategoryValue}' offset={_offset} -> +{list.Count} 条");
        }
        catch (Exception ex)
        {
            if (seq == _searchSeq)
            {
                ResourceStatus = "搜索失败（可能是网络问题）：" + ex.Message + "。可以点「搜索」重试。";
                UserNotice.Error("搜索失败，请检查网络后点「搜索」重试");
                if (!append)
                {
                    ShowResourceLoading = true;
                    ResourceLoadingState = PCL.Neo.Controls.MyLoading.LoadingState.Error;
                    ResourceLoadingText = "搜索失败，点「搜索」重试";
                }
            }
        }
        finally
        {
            if (seq == _searchSeq) IsLoading = false;
        }
    }

    [RelayCommand]
    private void DownloadResource() => DownloadProject(SelectedProject);

    /// <summary>列表项右侧「下载」自带项目，不用先点中再操作。</summary>
    [RelayCommand]
    private void DownloadProject(ModProjectCard? card)
    {
        var proj = card ?? SelectedProject;
        if (proj is null)
        {
            ResourceStatus = "请先选择一个项目";
            return;
        }

        ResourceStatus = $"已加入后台下载：{proj.Title}（可在「下载管理」查看进度）";
        _downloadManager.Enqueue($"下载 {proj.Title}", async (item, ct) =>
        {
            var onP = MakeProgressSink(item);
            var onS = MakeStatusSink(item);
            await DoDownloadResourceAsync(proj, onP, onS, ct);
        });
        UpdateDownloadManagerStatus();
    }

    /// <summary>下载选中的资源到游戏目录（后台执行体）。</summary>
    private async Task DoDownloadResourceAsync(ModProjectCard proj, Action<double> onProgress, Action<string> onStatus,
        CancellationToken ct)
    {
        try
        {
            onStatus("正在查询可用文件…");
            var loader = NeedsLoaderChoice ? ResourceLoader : null;
            var files = await RemoteApis.ModrinthFilesAsync(proj.Id,
                string.IsNullOrWhiteSpace(TargetGameVersion) ? null : TargetGameVersion, loader);

            if (files.Count == 0)
            {
                // 放宽限制再试一次（很多项目不标 game_versions）
                files = await RemoteApis.ModrinthFilesAsync(proj.Id, null, loader);
            }

            var file = files.FirstOrDefault();
            if (file is null)
            {
                onStatus("该项目没有可下载的文件");
                return;
            }

            // 文件名来自 Modrinth 的远端 JSON：含 .. / 绝对路径时必须拒绝，
            // 否则 Path.Combine 会跳出 mods/resourcepacks 目录覆盖任意文件
            var fileName = Path.GetFileName(file.FileName);
            if (string.IsNullOrWhiteSpace(fileName) || fileName != file.FileName)
            {
                onStatus("文件名不合法，已拒绝下载：" + file.FileName);
                _log.Error($"拒绝非法文件名：{file.FileName}");
                return;
            }

            var dir = Path.Combine(_settings.GameDirectory, TargetSubDirectory);
            Directory.CreateDirectory(dir);
            var dest = Path.Combine(dir, fileName);

            onStatus($"正在下载 {fileName}…");
            var progress = new Progress<double>(onProgress);
            await RemoteApis.DownloadFileAsync(file.Url, dest, progress, ct);

            onProgress(100);
            // 数据包要放进 saves/<存档>/datapacks、整合包要导入才生效，这里只是「下到磁盘」，
            // 文案要说清楚，别让用户以为已经装好了
            onStatus(Category switch
            {
                3 => $"已下载到 modpacks/{fileName}（.mrpack 需在启动器里导入后才会生效）",
                4 => $"已下载到 datapacks/{fileName}（需放进 saves/<存档>/datapacks 才生效）",
                _ => $"已下载到 {TargetSubDirectory}/{fileName}"
            });
            _log.Info($"资源已保存：{dest}");
        }
        catch (OperationCanceledException)
        {
            onStatus("已取消");
            throw;
        }
        catch (Exception ex)
        {
            onStatus("下载失败：" + ex.Message);
            throw;
        }
    }

    partial void OnSelectedProjectChanged(ModProjectCard? value)
    {
        if (value is not null) ResourceStatus = $"{value.Title} · {value.DownloadsText}";
    }

    // ---------------- 三步安装（选版本 → 选加载器 → 启动器内安装） ----------------

    /// <summary>可选加载器，顺序与 PCL 的安装页一致。</summary>
    public string[] InstallerKinds { get; } = ["原版", "Fabric", "Forge", "NeoForge", "Legacy Fabric", "OptiFine"];

    [ObservableProperty] private string _installerKind = "原版";
    [ObservableProperty] private LoaderBuild? _installerBuild;

    /// <summary>步骤二里要选的加载器版本列表。</summary>
    public ObservableCollection<LoaderBuild> InstallerBuilds { get; } = [];

    /// <summary>选了具体加载器才需要挑版本。</summary>
    public bool NeedsInstallerBuild => InstallerKind != "原版";

    /// <summary>步骤二的一句提示。</summary>
    public string InstallerHint => InstallerKind switch
    {
        "原版" => "只装原版，装完直接回首页启动。",
        "Fabric" => "轻量、更新快，模组生态最大。",
        "Forge" => "老牌加载器，整合包兼容性最好。",
        "NeoForge" => "Forge 的社区分支，1.20.2 之后的新选择。",
        "Legacy Fabric" => "给 1.13 及更早版本用的 Fabric 分支。",
        "OptiFine" => "光影与优化；安装器会在启动器内部无窗口完成补丁。",
        _ => ""
    };

    partial void OnInstallerKindChanged(string value)
    {
        OnPropertyChanged(nameof(NeedsInstallerBuild));
        OnPropertyChanged(nameof(InstallerHint));
        _ = LoadInstallerBuildsAsync();
    }

    /// <summary>步骤二：按当前选中版本拉取加载器版本列表。</summary>
    private async Task LoadInstallerBuildsAsync()
    {
        InstallerBuilds.Clear();
        InstallerBuild = null;
        if (!NeedsInstallerBuild || SelectedVersion is null) return;

        var mc = SelectedVersion.Id;
        var seq = ++_installerSeq;
        LoaderStatus = $"正在获取 {InstallerKind} 版本…";
        try
        {
            var list = await FetchLoaderBuildsAsync(InstallerKind, mc);
            if (seq != _installerSeq) return;
            foreach (var b in list) InstallerBuilds.Add(b);
            InstallerBuild = InstallerBuilds.FirstOrDefault();
            LoaderStatus = list.Count > 0
                ? $"{InstallerKind}：共 {list.Count} 个版本"
                : $"没有适用于 {mc} 的 {InstallerKind} 版本";
        }
        catch (Exception ex)
        {
            if (seq == _installerSeq) { LoaderStatus = ""; UserNotice.Error($"获取加载器版本失败：{ex.Message}"); }
        }
    }

    /// <summary>按名字取加载器版本列表（左侧分类面板与三步安装共用）。</summary>
    private static Task<IReadOnlyList<LoaderBuild>> FetchLoaderBuildsAsync(string kind, string mc) => kind switch
    {
        "Fabric" => RemoteApis.FabricLoadersAsync(mc),
        "Forge" => RemoteApis.ForgeBuildsAsync(mc),
        "NeoForge" => RemoteApis.NeoForgeBuildsAsync(mc),
        "Legacy Fabric" => RemoteApis.LegacyFabricLoadersAsync(mc),
        "OptiFine" => RemoteApis.OptifineBuildsAsync(mc),
        _ => Task.FromResult<IReadOnlyList<LoaderBuild>>([])
    };

    /// <summary>
    /// 把「三步安装」委托给后台下载队列。装原版 → 装加载器 → 补齐依赖，全部由启动器自己完成。
    /// </summary>
    [RelayCommand]
    private void InstallWizard()
    {
        if (SelectedVersion is null)
        {
            Status = "请先在列表里选一个版本";
            return;
        }

        var mc = SelectedVersion.Id;
        var kind = InstallerKind;
        var build = InstallerBuild;
        Status = $"已加入后台下载：{kind} {mc}（可在「下载管理」查看进度）";
        _downloadManager.Enqueue($"安装 {kind} {mc}", async (item, ct) =>
        {
            var onP = MakeProgressSink(item);
            var onS = MakeStatusSink(item);
            await DoInstallWizardAsync(mc, kind, build, onP, onS, ct);
        });
        UpdateDownloadManagerStatus();
    }

    /// <summary>三步安装执行体（后台）。</summary>
    private async Task DoInstallWizardAsync(string mc, string kind, LoaderBuild? build,
        Action<double> onProgress, Action<string> onStatus, CancellationToken ct)
    {
        // 安装恢复：记录 versions 目录现状，失败 / 取消时清理本次新建的半成品版本目录。
        // 只清"版本可用之前"的中断；原版装完、或加载器版本 id 已产出（即便依赖没下全）都算可用，保留。
        var recovery = InstallRecovery.Begin(_settings.GameDirectory);
        var versionReady = false;
        var versionIdForRecovery = "";
        try
        {
            // 步骤一：原版
            onStatus($"正在安装原版 {mc}…");
            var ok = await RunCoreDownloadAsync(mc, p => onProgress(p * 45), m => onStatus(m), ct);

            if (!ok)
            {
                onStatus($"原版 {mc} 安装失败（详见运行日志）");
                return;
            }

            onProgress(45);

            if (kind == "原版")
            {
                versionReady = true;
                versionIdForRecovery = mc;
                onProgress(100);
                onStatus($"{mc} 安装完成，回首页即可启动");
                _log.Info($"原版安装完成：{mc}");
                return;
            }

            // 选了加载器却没取到版本（列表还在加载 / 接口失败）：必须报错，
            // 不能当作"原版装完就算成功"，那会把加载器没装的失败伪装成安装完成
            if (build is null)
            {
                onStatus($"{kind} 的版本列表没取到，无法继续安装（可稍后重试）");
                _log.Error($"{kind} 安装中止：未选中加载器版本");
                return;
            }

            // 步骤二/三：加载器（复用加载器面板的同一套实现）
            TargetGameVersion = mc;
            onStatus($"原版已就绪，正在安装 {kind} {build.Id}…");

            var versionId = await InstallLoaderByKindAsync(kind, build, mc, onProgress, onStatus, ct);
            if (versionId.Length == 0)
            {
                onStatus($"{kind} 安装失败（详见运行日志）");
                return;
            }

            // 版本 id 已经产出 → 视作版本可用，即使后续依赖没下全也不回滚（用户可重试启动补齐）
            versionReady = true;
            versionIdForRecovery = versionId;

            onProgress(88);
            onStatus("正在补齐依赖（库文件 / 资源）…");
            var okDeps = await RunCoreDownloadAsync(versionId, p => onProgress(88 + p * 0.12), m => onStatus(m), ct);

            onProgress(100);
            onStatus(okDeps
                ? $"{versionId} 安装完成，回首页即可启动"
                : $"{versionId} 依赖没下全，可回首页重试启动");
            _log.Info($"三步安装结束：{versionId} deps={okDeps}");
        }
        catch (OperationCanceledException)
        {
            onStatus("已取消");
            throw;
        }
        catch (Exception ex)
        {
            onStatus("安装失败：" + ex.Message);
            _log.Error($"三步安装失败：{ex.Message}");
            throw;
        }
        finally
        {
            if (versionReady)
                InstallRecovery.Commit(recovery, versionIdForRecovery);
            else
            {
                var cleaned = InstallRecovery.Rollback(recovery, m => _log.Info(m));
                if (cleaned.Count > 0)
                    _log.Info($"{kind} 安装中断，已清理半成品版本：{string.Join("、", cleaned)}");
            }
        }
    }

    /// <summary>按加载器名分派安装，返回版本 id（失败为空串）。</summary>
    private async Task<string> InstallLoaderByKindAsync(string kind, LoaderBuild build, string mc,
        Action<double>? onProgress = null, Action<string>? onStatus = null, CancellationToken ct = default) => kind switch
    {
        "Fabric" => await InstallProfileAsync($"正在写入 Fabric {build.Id} 的版本文件…", onStatus,
            () => RemoteApis.FabricInstallAsync(mc, build.Id, _settings.GameDirectory)),
        "Legacy Fabric" => await InstallProfileAsync($"正在写入 Legacy Fabric {build.Id} 的版本文件…", onStatus,
            () => RemoteApis.LegacyFabricInstallAsync(mc, build.Id, _settings.GameDirectory)),
        "Forge" => await InstallMinecraftStyleInstallerAsync("Forge",
            RemoteApis.ForgeInstallerUrls(mc, build.Id), build, mc, onProgress, onStatus, ct),
        "NeoForge" => await InstallMinecraftStyleInstallerAsync("NeoForge",
            RemoteApis.NeoForgeInstallerUrls(build.Extra.Length > 0 ? build.Extra : build.Id), build, mc, onProgress, onStatus, ct),
        "OptiFine" => await InstallOptifineAsync(build, mc, onProgress, onStatus, ct),
        _ => ""
    };

    // ---------------- 目标版本变化 ----------------

    partial void OnTargetGameVersionChanged(string value)
    {
        if (ShowResourceList && Projects.Count == 0) _ = SearchResourcesAsync();
    }

    /// <summary>Fabric 系：只写版本 JSON，随后由核心下载依赖。</summary>
    private async Task<string> InstallProfileAsync(string status, Action<string>? onStatus, Func<Task<string>> write)
    {
        onStatus?.Invoke(status);
        var id = await write();
        _log.Info($"已写入版本文件：{id}");
        return id;
    }

    /// <summary>取一个可用的 java 可执行文件：设置里的优先，否则自动挑 JDK。</summary>
    private async Task<string> ResolveJavaAsync()
    {
        var java = _settings.JavaPath;
        if (!string.IsNullOrWhiteSpace(java) && File.Exists(java)) return java;

        var javas = await _backend.DetectJavaAsync();
        return javas.OrderByDescending(j => j.Major).FirstOrDefault(j => j.Major >= 8)?.Path
               ?? javas.FirstOrDefault()?.Path ?? "java";
    }

    /// <summary>按目标 MC 版本挑 Java：够用里最低的那个，别一上来就用 25 去跑 1.20.1。</summary>
    private async Task<string> ResolveJavaForAsync(string mcVersion)
    {
        var needed = RequiredJavaMajor(mcVersion);
        var javas = await _backend.DetectJavaAsync();

        // needed <= 0 表示版本号解析不出来（快照 / 自定义名），这时挑最高的 JDK 最安全
        var best = (needed > 0
                       ? javas.Where(j => j.Major >= needed).OrderBy(j => j.Major).FirstOrDefault()
                       : null)
                   ?? javas.OrderByDescending(j => j.Major).FirstOrDefault(j => j.Major >= 8);
        if (best is null) return await ResolveJavaAsync();

        _log.Info($"按 {mcVersion} 选择 Java {best.Major}：{best.Path}");
        return best.Path;
    }

    /// <summary>MC 版本对应的最低 Java 主版本；解析不出来返回 0（表示未知）。</summary>
    private static int RequiredJavaMajor(string mcVersion)
    {
        // 1.20.5-pre1 / 1.21-rc1 这类后缀要先去掉，否则 patch 解析失败会退回 Java 17
        var core = mcVersion.Split('-')[0];
        var parts = core.Split('.');
        if (parts.Length < 2 || !int.TryParse(parts[0], out var major) || major != 1) return 0;

        var minor = int.TryParse(parts[1], out var mi) ? mi : 0;
        var patch = parts.Length > 2 && int.TryParse(parts[2], out var pa) ? pa : 0;
        if (minor == 0) return 0; // 24w14a 之类的快照

        if (minor >= 21) return 21;          // 1.21+ 要求 21
        if (minor == 20 && patch >= 5) return 21;
        if (minor >= 18) return 17;
        if (minor == 17) return 16;
        return 8;
    }

    /// <summary>记录安装前的版本目录，安装后比对找出新出现的版本 id。</summary>
    private HashSet<string> SnapshotVersions()
    {
        var dir = Path.Combine(_settings.GameDirectory, "versions");
        return Directory.Exists(dir)
            ? Directory.GetDirectories(dir).Select(Path.GetFileName).OfType<string>().ToHashSet()
            : [];
    }

    private string FindNewVersion(HashSet<string> before, params string[] guesses)
    {
        var after = SnapshotVersions();
        var added = after.Where(n => !before.Contains(n)).ToList();
        if (added.Count == 1) return added[0];
        if (added.Count > 1) return added.OrderByDescending(n => n.Length).First();
        // 没新增目录时回退到猜测的名字（覆盖"重装同一版本"的情况）
        return guesses.FirstOrDefault(g => g.Length > 0 && after.Contains(g)) ?? "";
    }

    /// <summary>
    /// Forge / NeoForge 共用：下载官方安装器 → java -jar --installClient → 检出注册的版本 id。
    /// 两者的安装器参数完全一致，所以复用同一条流程。
    /// </summary>
    private async Task<string> InstallMinecraftStyleInstallerAsync(string name, string[] urls,
        LoaderBuild build, string mc, Action<double>? onProgress = null, Action<string>? onStatus = null,
        CancellationToken ct = default)
    {
        var jar = Path.Combine(Path.GetTempPath(), $"{name.ToLowerInvariant()}-installer-{build.Id}.jar");

        try
        {
            Exception? last = null;
            foreach (var url in urls)
            {
                try
                {
                    onProgress?.Invoke(0);
                    onStatus?.Invoke($"正在下载 {name} 安装器…");
                    var progress = new Progress<double>(p => onProgress?.Invoke(p * 40));
                    await RemoteApis.DownloadFileAsync(url, jar, progress, ct);
                    last = null;
                    break;
                }
                catch (Exception ex)
                {
                    last = ex;
                    _log.Warn($"{name} 安装器下载失败（{url}）：{ex.Message}");
                }
            }

            if (last is not null) throw last;

            // 安装器要求目录里有 launcher_profiles.json
            var profiles = Path.Combine(_settings.GameDirectory, "launcher_profiles.json");
            if (!File.Exists(profiles))
                await File.WriteAllTextAsync(profiles, "{\"profiles\":{},\"settings\":{},\"version\":3}");

            // 装安装器要用「够用的最低 JDK」：老 Forge（1.12.2 等）在新 JDK 上跑不起来，
            // 而以前这里取的是机器上最高的 JDK
            var java = await ResolveJavaForAsync(mc);
            var before = SnapshotVersions();

            onProgress?.Invoke(40);
            onStatus?.Invoke($"正在运行 {name} 安装器（可能需要几分钟）…");
            _log.Info($"运行 {name} 安装器：{java} -jar {jar} --installClient（目标 {mc} / {build.Id}）");

            var psi = new ProcessStartInfo
            {
                FileName = java,
                Arguments = $"-jar \"{jar}\" --installClient \"{_settings.GameDirectory}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = ChildProcessRegistry.Start(psi);

            // 安装器的输出里有进度信息，逐行丢进日志
            p.OutputDataReceived += (_, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data)) _log.Info($"[{name}] {e.Data.Trim()}");
            };
            p.ErrorDataReceived += (_, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data)) _log.Warn($"[{name}] {e.Data.Trim()}");
            };
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();

            // 取消 / 10 分钟硬超时都会终止安装器
            using var hard = new CancellationTokenSource(TimeSpan.FromMinutes(10));
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, hard.Token);
            try
            {
                await p.WaitForExitAsync(linked.Token);
            }
            catch (OperationCanceledException)
            {
                try { p.Kill(); } catch { }
                onStatus?.Invoke($"{name} 安装器被取消或超时");
                _log.Error($"{name} 安装器被取消或超时，已终止");
                return "";
            }

            onProgress?.Invoke(80);
            // NeoForge 在 1.20.1 上注册的目录名是 {mc}-forge-{v}，1.21+ 才是 neoforge-{v}。
            // 这里按「加载器名字」判断，不能看 Category —— 三步安装时 Category 是 1/9。
            var guesses = name == "NeoForge"
                ? new[] { $"neoforge-{build.Id}", $"{mc}-forge-{build.Id}" }
                : new[] { $"{mc}-forge-{build.Id}" };
            var id = FindNewVersion(before, guesses);
            if (id.Length == 0)
            {
                _log.Error($"{name} 安装器退出码 {p.ExitCode}，但 versions 目录里没出现新版本");
            }
            else
            {
                _log.Info($"{name} 安装器完成，产出版本 {id}");
            }

            return id;
        }
        finally
        {
            // 安装器 jar 有几 MB，装完就删，别在 /tmp 里越堆越多
            try
            {
                if (File.Exists(jar)) File.Delete(jar);
            }
            catch
            {
                // 删不掉就算了
            }
        }
    }

    /// <summary>
    /// OptiFine：全部在启动器内完成 —— 先确保原版在位，再下安装器，
    /// 然后无窗口调用 <c>optifine.Installer</c> 打补丁（不弹外部安装器窗口）。
    /// </summary>
    private async Task<string> InstallOptifineAsync(LoaderBuild build, string mc,
        Action<double>? onProgress = null, Action<string>? onStatus = null, CancellationToken ct = default)
    {
        var parts = build.Extra.Split('|');
        if (parts.Length < 2)
        {
            onStatus?.Invoke("该 OptiFine 条目缺少类型信息，无法安装");
            return "";
        }

        var type = parts[0];
        var patch = parts[1];

        // 1. OptiFine 要拿原版 jar 打补丁，先确保原版装好
        var vanillaJar = Path.Combine(_settings.GameDirectory, "versions", mc, mc + ".jar");
        var vanillaJson = Path.Combine(_settings.GameDirectory, "versions", mc, mc + ".json");
        if (!File.Exists(vanillaJar) || !File.Exists(vanillaJson))
        {
            onStatus?.Invoke($"OptiFine 需要原版 {mc}，正在先安装原版…");
            var okVanilla = await RunCoreDownloadAsync(mc, p => onProgress?.Invoke(p * 45), m => onStatus?.Invoke(m), ct);
            if (!okVanilla || !File.Exists(vanillaJar))
            {
                onStatus?.Invoke($"原版 {mc} 没装成功，OptiFine 无法继续");
                return "";
            }
        }

        // 2. 下 OptiFine 安装器（官方两步跳转，失败回退 BMCLAPI）
        var dir = Path.Combine(_settings.GameDirectory, "optifine");
        Directory.CreateDirectory(dir);
        var jar = Path.Combine(dir, build.Id);

        if (!File.Exists(jar))
        {
            onStatus?.Invoke($"正在下载 {build.Id}…");
            await RemoteApis.OptifineDownloadAsync(mc, type, patch, build.Id, jar,
                new Progress<double>(p => onProgress?.Invoke(45 + p * 15)), ct);
        }

        // 3. 无窗口安装
        var expectedId = RemoteApis.OptifineVersionId(mc, type, patch);
        var java = await ResolveJavaForAsync(mc);

        onProgress?.Invoke(60);
        onStatus?.Invoke("正在应用 OptiFine 补丁（无窗口，几分钟）…");

        var result = await LoaderInstaller.InstallOptifineAsync(jar, mc, _settings.GameDirectory, java,
            expectedId, line => _log.Info(line));

        if (!result.Ok)
        {
            onStatus?.Invoke(result.Message);
            return "";
        }

        onProgress?.Invoke(85);
        onStatus?.Invoke($"OptiFine 已安装：{result.VersionId}");
        return result.VersionId;
    }

    // ---------------- 版本管理（删除已安装游戏） ----------------

    /// <summary>
    /// 列出本地实例。走 GameDirectoryResolver，同时认官方 versions/ 与多实例清单两种布局，
    /// 混着放也能合并；不再只看 &lt;root&gt;/versions/&lt;id&gt;/&lt;id&gt;.json 这一种写法。
    /// </summary>
    [RelayCommand]
    private async Task RefreshVersionsAsync()
    {
        IsLoading = true;
        VersionStatus = "正在读取已安装实例…";
        InstalledVersions.Clear();
        try
        {
            var snapshot = await Task.Run(() =>
                GameDirectoryResolver.Resolve(_settings.GameDirectory));
            foreach (var i in snapshot.Instances)
            {
                var item = new InstalledVersionItem(i.Id, i.Ready, i.DeleteTarget, i.LayoutLabel, i.VersionJson);
                InstalledVersions.Add(item);
            }
            VersionStatus = InstalledVersions.Count > 0
                ? $"共 {InstalledVersions.Count} 个实例 · {snapshot.Description}"
                : snapshot.Description;
        }
        catch (Exception ex)
        {
            VersionStatus = ""; UserNotice.Error($"读取失败：{ex.Message}");
            _log.Error($"读取已安装版本失败：{ex.Message}");
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>第一步：点「删除」只是进入确认态，避免误删。</summary>
    [RelayCommand]
    private void RequestDelete(InstalledVersionItem? item)
    {
        if (item is null) return;
        foreach (var v in InstalledVersions) v.IsConfirming = false;
        item.IsConfirming = true;
    }

    /// <summary>取消删除确认。</summary>
    [RelayCommand]
    private void CancelDelete(InstalledVersionItem? item)
    {
        if (item is not null) item.IsConfirming = false;
    }

    /// <summary>确认删除：移除 versions/&lt;id&gt; 目录。</summary>
    [RelayCommand]
    private async Task ConfirmDeleteAsync(InstalledVersionItem? item)
    {
        if (item is null) return;
        item.IsConfirming = false;
        VersionStatus = $"正在删除 {item.Id}…";
        try
        {
            await Task.Run(() =>
            {
                // 删除目标由解析器给出（官方=versions/<id>，多实例=实例根目录）。
                // 必须确认它严格位于游戏目录内部，防止路径算错时把整个游戏目录删掉。
                var root = Path.GetFullPath(_settings.GameDirectory)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (string.IsNullOrWhiteSpace(item.TargetPath))
                    throw new InvalidOperationException("无法定位实例目录，已取消删除");
                var target = Path.GetFullPath(item.TargetPath)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                var prefix = root + Path.DirectorySeparatorChar;
                if (!target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("拒绝删除：目标不在游戏目录内");
                if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
            });
            InstalledVersions.Remove(item);
            VersionStatus = $"已删除 {item.Id}";
            _log.Info($"删除版本：{item.Id}");
        }
        catch (Exception ex)
        {
            VersionStatus = ""; UserNotice.Error($"删除失败：{ex.Message}");
            _log.Error($"删除版本失败 {item.Id}：{ex.Message}");
        }
    }

    // ---------------- 实例管理：重命名 / 打开目录 / 导出 ----------------

    /// <summary>点「重命名」进入输入态，预填旧名字方便改。</summary>
    [RelayCommand]
    private void RequestRename(InstalledVersionItem? item)
    {
        if (item is null) return;
        foreach (var v in InstalledVersions) v.IsRenaming = false;
        item.IsRenaming = true;
        NewVersionName = item.Id;
    }

    [RelayCommand]
    private void CancelRename(InstalledVersionItem? item)
    {
        if (item is not null) item.IsRenaming = false;
    }

    /// <summary>确认重命名：调 InstanceManager，成功后刷新实例列表。</summary>
    [RelayCommand]
    private async Task ConfirmRenameAsync(InstalledVersionItem? item)
    {
        if (item is null) return;
        var result = InstanceManager.Rename(item.VersionJson, item.Id, NewVersionName, _settings.GameDirectory);
        item.IsRenaming = false;
        VersionStatus = result.Message;
        if (result.Ok)
        {
            _log.Info($"重命名实例：{result.OldId} → {result.NewId}");
            await RefreshVersionsAsync();
        }
        else
        {
            _log.Error($"重命名失败：{result.Message}");
        }
    }

    /// <summary>用系统文件管理器打开实例目录。</summary>
    [RelayCommand]
    private void OpenInstanceFolder(InstalledVersionItem? item)
    {
        if (item is null) return;
        if (!InstanceManager.OpenFolder(item.TargetPath))
            VersionStatus = ""; UserNotice.Error("打开目录失败：路径不存在或系统拒绝打开");
    }

    /// <summary>导出实例为 zip（配置文件排除缓存类大文件由 zip 自身压缩处理）。</summary>
    [RelayCommand]
    private async Task ExportInstanceAsync(InstalledVersionItem? item)
    {
        if (item is null) return;
        VersionStatus = $"正在导出 {item.Id}…";
        try
        {
            var savePath = await _storage.SaveFile("导出实例", item.Id, ".zip");
            if (string.IsNullOrWhiteSpace(savePath)) { VersionStatus = "已取消导出"; return; }
            var path = await Task.Run(() =>
                InstanceManager.ExportZip(item.TargetPath, item.Id, savePath));
            VersionStatus = string.IsNullOrWhiteSpace(path)
                ? "导出失败：实例目录不存在" : $"已导出到 {path}";
            _log.Info($"导出实例 {item.Id} → {path}");
        }
        catch (Exception ex)
        {
            VersionStatus = ""; UserNotice.Error($"导出失败：{ex.Message}");
            _log.Error($"导出实例失败：{ex.Message}");
        }
    }

    // ---------------- 下载管理（后台下载队列） ----------------

    /// <summary>取消一条进行中的下载。</summary>
    [RelayCommand]
    private void CancelDownload(BackgroundDownload? item)
    {
        if (item is null) return;
        _downloadManager.Cancel(item);
        UpdateDownloadManagerStatus();
    }

    /// <summary>从队列里移除一条（进行中会先取消）。</summary>
    [RelayCommand]
    private void RemoveDownload(BackgroundDownload? item)
    {
        if (item is null) return;
        _downloadManager.Remove(item);
        UpdateDownloadManagerStatus();
    }

    /// <summary>清空已结束的任务。</summary>
    [RelayCommand]
    private void ClearFinishedDownloads()
    {
        _downloadManager.ClearFinished();
        UpdateDownloadManagerStatus();
    }

    private void UpdateDownloadManagerStatus()
    {
        DownloadManagerStatus = _downloadManager.ActiveCount > 0
            ? $"进行中 {_downloadManager.ActiveCount} 个，共 {_downloadManager.Items.Count} 个任务"
            : $"共 {_downloadManager.Items.Count} 个任务（无进行中）";
    }

    /// <summary>把后台任务的进度回写到 item 与（本页存活时）页面进度条，统一走 UI 线程。</summary>
    private Action<double> MakeProgressSink(BackgroundDownload item) =>
        p => Dispatcher.UIThread.Post(() =>
        {
            item.Progress = p;
            if (IsActive) Progress = p;
        });

    /// <summary>把后台任务的文本回写到 item（页面文本由入队处统一给一句提示，避免互相覆盖）。</summary>
    /// <summary>
    /// 后台任务的状态文字只留作「下载管理」里的进度记录；
    /// 结果类信息一律用左下角通知呈现（PCL 风格），不再让用户去状态文字里找错误。
    /// </summary>
    private Action<string> MakeStatusSink(BackgroundDownload item) =>
        m => Dispatcher.UIThread.Post(() =>
        {
            item.StatusText = m;
            if (m.Contains("失败") || m.Contains("拒绝") || m.Contains("无法继续") || m.Contains("没成功"))
                UserNotice.Error(m);
            else if (m.Contains("已取消") || m.Contains("没下全") || m.Contains("缺少") || m.Contains("过期"))
                UserNotice.Warn(m);
            else if (m.Contains("安装完成") || m.Contains("已装进") || m.Contains("已导出"))
                UserNotice.Success(m);
        });
}
