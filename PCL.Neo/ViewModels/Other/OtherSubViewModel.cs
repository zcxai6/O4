using System.Collections.Generic;
using System.Linq;
using PCL.Neo.Services;

namespace PCL.Neo.ViewModels.Other;

/// <summary>其他页右侧内容：按左侧选中项显示对应说明。</summary>
[SubViewModel(typeof(OtherViewModel))]
public partial class OtherSubViewModel : ViewModelBase
{
    private readonly OtherSession _session;

    private int _panel = 1;

    public OtherSubViewModel(OtherSession session)
    {
        _session = session;
        _panel = session.Category < 0 ? 1 : session.Category;
        _session.Changed += OnSessionChanged;
        IsActive = true;
    }

    private void OnSessionChanged(int category)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            _panel = category;
            OnPropertyChanged(nameof(HeaderText));
            OnPropertyChanged(nameof(Body));
            OnPropertyChanged(nameof(Paragraphs));
        });
    }

    /// <summary>
    /// 按段落切分正文，供界面逐段渲染。
    /// <para>
    /// 不能直接把带空行的整段文本丢给一个 TextBlock —— Avalonia 的文本布局遇到空行
    /// 会把后续所有行丢掉（实测只画出第一行，某些写法甚至让布局死循环卡住 UI）。
    /// 所以这里按空行切成段落，每段最多含单换行，界面用 ItemsControl 一段一个 TextBlock。
    /// </para>
    /// </summary>
    public IReadOnlyList<string> Paragraphs => Body
        .Split('\n')
        .Aggregate(new List<string> { "" }, (acc, line) =>
        {
            if (line.Trim().Length == 0) acc.Add("");
            else acc[^1] += (acc[^1].Length == 0 ? "" : "\n") + line;
            return acc;
        })
        .Where(p => p.Length > 0)
        .ToArray();

    public string HeaderText => _panel switch
    {
        1 => "帮助",
        2 => "常见问题",
        3 => "百宝箱",
        4 => "反馈与投票",
        5 => "关于与鸣谢",
        6 => "开源许可",
        _ => "其他"
    };

    public string Body => _panel switch
    {
        1 => """
              PCL.Neo 是 PCL2 的跨平台分支，界面与交互沿用 PCL2。

              · 版本下载：顶部「版本下载」→ 左侧选中 Minecraft → 右侧挑版本 → 开始下载
              · 启动游戏：顶部「主页」→ 选择版本 → 启动
              · 目录与内存：顶部「设置」→「启动选项」

              下载由本工程自带的 C++ 核心完成（aria2 多线程）。
             """,
        2 => """
              问：下载卡住或很慢怎么办？
              答：到「设置」→「杂项」开启 BMCLAPI 镜像；镜像不可用时程序会自动回退官方源。

              问：提示找不到 Java？
              答：到「设置」→「Java 与内存」点「重新检测」。列表来自本机扫描。

              问：装好的版本在哪？
              答：「设置」→「启动选项」里的游戏目录，版本位于其下的 versions 文件夹。
             """,
        3 => "百宝箱（小工具集）尚未接入。\n后续会加入日志查看、存档备份、模组批量重命名等。",
        4 => "反馈与投票渠道尚未接入。\n可在源码仓库提交 Issue。",
        5 => """
              PCL2 —— 原作者龙腾猫跃（Meloong），本工程的界面结构、配色与图标均以其为准。
              PCL.Neo —— 上游跨平台分支（Avalonia），提供本工程的外壳工程基线。
              Avalonia UI —— 跨平台界面框架。
              aria2 —— 下载核心。
              lucide —— 图标形状参考。

              谢谢所有上游作者。
             """,
        6 => """
              本工程遵循上游的开源许可（见仓库 LICENSE）。

              第三方组件：
              · Avalonia UI（MIT）
              · CommunityToolkit.Mvvm（MIT）
              · aria2（GPLv2）
              · libcurl（MIT）
             """,
        _ => ""
    };
}
