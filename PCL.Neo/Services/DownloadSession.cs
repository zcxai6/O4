using Avalonia.Media;

namespace PCL.Neo.Services;

/// <summary>
/// 下载页左右两侧（左导航 / 右内容）共享的轻量状态：
/// 选中分类 + 当前下载的版本，避免两个 ViewModel 互相持有引用。
/// </summary>
public sealed class DownloadSession
{
    private int _category = 1;

    /// <summary>左侧分类编号，1 = Minecraft（安装）。</summary>
    public int Category
    {
        get => _category;
        set
        {
            if (_category == value) return;
            _category = value;
            CategoryChanged?.Invoke(value);
        }
    }

    /// <summary>用户在右侧列表中选中的待安装版本 id。</summary>
    public string? SelectedVersionId { get; set; }

    public event System.Action<int>? CategoryChanged;
}

/// <summary>PCL 使用的图标几何（24x24 视图，源自 lucide 线条图标）。</summary>
public static class PclIcons
{
    public static readonly Geometry Cube = Geometry.Parse(
        "M12 2 21 7v10l-9 5-9-5V7z M3 7l9 5 9-5 M12 12v10");

    public static readonly Geometry Puzzle = Geometry.Parse(
        "M9 3h6v3a2 2 0 1 0 0 4v3H9v-3a2 2 0 1 1 0-4z");

    public static readonly Geometry Package = Geometry.Parse(
        "M21 16V8l-9-5-9 5v8l9 5z M3.3 7 12 12l8.7-5 M12 22V12");

    public static readonly Geometry FileArchive = Geometry.Parse(
        "M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z M14 2v6h6 M10 12h4 M10 16h4");

    public static readonly Geometry Layers = Geometry.Parse(
        "M12 2 2 7l10 5 10-5z M2 12l10 5 10-5 M2 17l10 5 10-5");

    public static readonly Geometry Sparkles = Geometry.Parse(
        "M12 3l1.9 5.1L19 10l-5.1 1.9L12 17l-1.9-5.1L5 10l5.1-1.9z");

    public static readonly Geometry Globe = Geometry.Parse(
        "M12 2a10 10 0 1 0 0 20 10 10 0 0 0 0-20z M2 12h20 M12 2a15 15 0 0 1 4 10 15 15 0 0 1-4 10 15 15 0 0 1-4-10 15 15 0 0 1 4-10z");

    // ---------- 联机页图标（lucide 线条风格，24x24 视图）----------

    public static readonly Geometry Server = Geometry.Parse(
        "M3 4h18v7H3z M3 13h18v7H3z M7 7.5h.01 M7 16.5h.01");

    public static readonly Geometry Plug = Geometry.Parse(
        "M12 22v-5 M9 8V2 M15 8V2 M6 8h12v6a6 6 0 0 1-12 0z");

    public static readonly Geometry Taowa = Geometry.Parse(
        "M12 2a3 3 0 1 0 0 6 3 3 0 0 0 0-6z M12 16a3 3 0 1 0 0 6 3 3 0 0 0 0-6z " +
        "M5 5a3 3 0 1 0 0 6 3 3 0 0 0 0-6z M19 5a3 3 0 1 0 0 6 3 3 0 0 0 0-6z " +
        "M7 7l3 3 M17 7l-3 3 M7 13l3-3 M17 13l-3-3");

    public static readonly Geometry Heart = Geometry.Parse(
        "M19 14c1.5-1.5 3-3.2 3-5.5A5.5 5.5 0 0 0 16.5 3C14.8 3 13.5 3.5 12 5c-1.5-1.5-2.8-2-4.5-2A5.5 5.5 0 0 0 2 8.5C2 10.8 3.5 12.5 5 14l7 7z");

    public static readonly Geometry Gauge = Geometry.Parse(
        "M12 14l4-4 M3.3 19a10 10 0 1 1 17.4 0");

    public static readonly Geometry Anvil = Geometry.Parse(
        "M7 10h10l2 4H5z M9 14v5h6v-5 M4 19h16");

    public static readonly Geometry Cat = Geometry.Parse(
        "M4 8 6 3l3 3h6l3-3 2 5v8a4 4 0 0 1-4 4H8a4 4 0 0 1-4-4z M9 13h.01 M15 13h.01");

    public static readonly Geometry Flask = Geometry.Parse(
        "M10 2v7L5 20a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2L14 9V2 M8.5 2h7");

    public static readonly Geometry Scroll = Geometry.Parse(
        "M19 17V5a2 2 0 0 0-2-2H4 M8 21h12a2 2 0 0 0 2-2v-1h-11v1a2 2 0 1 1-4 0V5a2 2 0 1 0-4 0v2h3");

    public static readonly Geometry Box = Geometry.Parse(
        "M12 2 3 7v10l9 5 9-5V7z");

    public static readonly Geometry Egg = Geometry.Parse(
        "M12 2c3 4 6 7.5 6 11a6 6 0 0 1-12 0c0-3.5 3-7 6-11z");

    public static readonly Geometry Refresh = Geometry.Parse(
        "M3 12a9 9 0 0 1 15.5-6.2L21 8 M21 3v5h-5 M21 12a9 9 0 0 1-15.5 6.2L3 16 M8 16H3v5");

    public static readonly Geometry Search = Geometry.Parse(
        "M11 3a8 8 0 1 0 0 16 8 8 0 0 0 0-16z M21 21l-4.3-4.3");

    public static readonly Geometry Download = Geometry.Parse(
        "M12 3v12 M7 10l5 5 5-5 M5 21h14");

    public static readonly Geometry Check = Geometry.Parse(
        "M4 12l5 5L20 6");

    // ---------- 设置 / 其他页图标（lucide 线条风格，24x24 视图）----------

    public static readonly Geometry Rocket = Geometry.Parse(
        "M12 2c3.5 1.6 6 5.2 6 9.2 0 2.5-1 4.6-2.6 6.1L12 19.5l-3.4-2.4C7 15.6 6 13.5 6 11.2c0-4 2.5-7.6 6-9.2z " +
        "M12 9.4a1.6 1.6 0 1 0 0 3.2 1.6 1.6 0 0 0 0-3.2z M8.6 17.4 6 21 M15.4 17.4 18 21");

    public static readonly Geometry Coffee = Geometry.Parse(
        "M17 8h1a3 3 0 0 1 0 6h-1 M3 8h14v8a4 4 0 0 1-4 4H7a4 4 0 0 1-4-4z M7 2v2 M11 2v2 M15 2v2");

    public static readonly Geometry BookMarked = Geometry.Parse(
        "M19 21l-7-4-7 4V5a2 2 0 0 1 2-2h10a2 2 0 0 1 2 2z");

    public static readonly Geometry Bubbles = Geometry.Parse(
        "M7.9 20A9 9 0 1 0 4 16.1L2 22z");

    public static readonly Geometry Palette = Geometry.Parse(
        "M12 2a10 10 0 1 0 0 20 2 2 0 0 0 2-2v-1a2 2 0 0 1 2-2h1a4 4 0 0 0 0-8z " +
        "M7.5 12a1 1 0 1 0 0-2 1 1 0 0 0 0 2z M10.5 8.5a1 1 0 1 0 0-2 1 1 0 0 0 0 2z " +
        "M15 7.5a1 1 0 1 0 0-2 1 1 0 0 0 0 2z");

    public static readonly Geometry MonitorCog = Geometry.Parse(
        "M8 21h8 M12 17v4 M4 3h16a1 1 0 0 1 1 1v10a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1z");

    public static readonly Geometry Info = Geometry.Parse(
        "M12 2a10 10 0 1 0 0 20 10 10 0 0 0 0-20z M12 16v-4 M12 8v0.1");

    public static readonly Geometry MessageCircle = Geometry.Parse(
        "M21 11.5a8.4 8.4 0 0 1-9 8.4 8.6 8.6 0 0 1-4-1L3 21l2.1-4a8.4 8.4 0 0 1-1.1-5.5A8.4 8.4 0 0 1 12.4 3.1 8.4 8.4 0 0 1 21 11.5z");

    public static readonly Geometry HelpCircle = Geometry.Parse(
        "M12 2a10 10 0 1 0 0 20 10 10 0 0 0 0-20z M9.1 9a3 3 0 0 1 5.8 1c0 2-3 2.5-3 4 M12 17v0.1");

    public static readonly Geometry ThumbsUp = Geometry.Parse(
        "M7 22H4a2 2 0 0 1-2-2v-7a2 2 0 0 1 2-2h3 M7 11l4.5-8a2.5 2.5 0 0 1 2.5 2.5V9h5a2 2 0 0 1 2 2.3l-1.3 8A2 2 0 0 1 17.7 21H7z");

    public static readonly Geometry Gift = Geometry.Parse(
        "M20 12v9H4v-9 M2 7h20v5H2z M12 22V7 " +
        "M12 7H8.5a2.5 2.5 0 1 1 0-5C12 2 12 7 12 7z M12 7h3.5a2.5 2.5 0 1 0 0-5C12 2 12 7 12 7z");

    public static readonly Geometry FileText = Geometry.Parse(
        "M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z M14 2v6h6 M9 13h6 M9 17h6");

    public static readonly Geometry Gear = Geometry.Parse(
        "M12 15a3 3 0 1 0 0-6 3 3 0 0 0 0 6z " +
        "M19.4 15a1.6 1.6 0 0 0 .3 1.8l.1.1a2 2 0 1 1-2.8 2.8l-.1-.1a1.6 1.6 0 0 0-1.8-.3 1.6 1.6 0 0 0-1 1.5V21a2 2 0 1 1-4 0v-.1a1.6 1.6 0 0 0-1-1.5 1.6 1.6 0 0 0-1.8.3l-.1.1a2 2 0 1 1-2.8-2.8l.1-.1a1.6 1.6 0 0 0 .3-1.8 1.6 1.6 0 0 0-1.5-1H3a2 2 0 1 1 0-4h.1a1.6 1.6 0 0 0 1.5-1 1.6 1.6 0 0 0-.3-1.8l-.1-.1a2 2 0 1 1 2.8-2.8l.1.1a1.6 1.6 0 0 0 1.8.3H9a1.6 1.6 0 0 0 1-1.5V3a2 2 0 1 1 4 0v.1a1.6 1.6 0 0 0 1 1.5 1.6 1.6 0 0 0 1.8-.3l.1-.1a2 2 0 1 1 2.8 2.8l-.1.1a1.6 1.6 0 0 0-.3 1.8V9a1.6 1.6 0 0 0 1.5 1H21a2 2 0 1 1 0 4h-.1a1.6 1.6 0 0 0-1.5 1z");

    public static readonly Geometry Folder = Geometry.Parse(
        "M3 7a2 2 0 0 1 2-2h4l2 2h8a2 2 0 0 1 2 2v9a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z");

    public static readonly Geometry Memory = Geometry.Parse(
        "M4 8h16v8H4z M7 8V5 M12 8V5 M17 8V5 M7 16v3 M12 16v3 M17 16v3");
}
