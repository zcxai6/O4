namespace PCL.Neo.Services;

/// <summary>
/// 应用内展示的开源协议文本。
/// <para>
/// 单文件发布（PublishSingleFile）后，仓库根的 LICENSE / LICENSE.Core 不会出现在 .app 里，
/// 用户点「设置 → 开源协议」将无内容可看。因此把两份原文内嵌为常量，
/// 同时 package-mac.sh 也会把这两份文件复制进 Contents/Resources 供离线查阅。
/// </para>
/// <para>
/// 修改本文件前请先同步仓库根的 LICENSE / LICENSE.Core，保持「应用内」与「仓库」一致。
/// </para>
/// </summary>
public static class OpenSourceLicenses
{
    /// <summary>仓库根 LICENSE：PCL 使用指南（原文，非法律文件）。</summary>
    public const string PclGuide = """
一、声明

本文件仅作为指南，不是法律文件或协议。但开发者在此承诺，在您遵守本指南且善意、合理使用的情况下，不会追究您的责任。
法律上，开发者仍保留所有权利（All Rights Reserved），若情况恶劣，仍可能将诉讼作为最终手段。



二、轻度使用

若您仅参考了本存储库中极小部分的内容，或您在制作与 PCL 的实质功能不存在任何重叠的软件，则为轻度使用。
其常见情形例如：
· 使用或参考存储库中极小部分的内容，来开发启动器或其他软件。
· 虽参考了较大量的内容，但制作的软件与 PCL 的实质功能不存在任何重叠。

若属于轻度使用，您需要：
1、以适当的形式给出署名。
2、不得将您的内容与 PCL 混淆，或暗示您的内容与 PCL 有关。
 　例如：您的内容不得使用 Planting Craft Launcher、PCL 手机版 等会造成混淆或暗示这与 PCL 有关的名称。



三、重度使用

若不符合轻度使用的情形，即为重度使用。
其常见情形例如：
· 基于本存储库进行修改。
· 参考存储库中较大量的内容，以制作或重新实现 PCL 的部分实质功能（例如启动或下载 Java 版 Minecraft，下载或管理 Mod 等）。

若属于重度使用，您需要：
1、明确表示您的内容是第三方基于 PCL 独立进行二次创作的产物。
2、您的内容的名称必须以 Plain Craft Launcher (PCL) 开头，并在其后添加足以表现其由第三方修改的后缀。
 　允许的示例：PCL 某服务器魔改版、PCL PR Collection、PCL (XX Bug Fix)、PCL XXX修改版。
 　禁止的示例：PCL 某服务器特供版（暗示由官方提供）、PCL 3、PCL 手机版、PCL++、PCL Pro（这像是官方的后续作品）。
3、在关于页面的首位给出龙腾猫跃的署名及对应的赞助链接，公开源代码，且继续使用本文件作为指南（可参考 CC BY-SC 协议）。
4、软件若有 Minecraft 启动功能，则应实现与 McLaunchPrecheck 函数一致的 Minecraft 正版购买弹窗与赞助弹窗。
5、软件在 Windows 系统上运行时，不应有与 PCL 的赞助解锁功能类似的功能或表现。
 　例如：界面的主要色相必须为蓝色（即使没有修改功能，改为其他色相也和需要赞助解锁的主题功能类似）。

————————————

说人话的备注：

因为没有法律专业人士检查，所以这不敢作为正式的法律协议，如果有专业人士愿意帮忙改一改我也很乐意……
这些规则主要是为了阻止恶意的使用和 “山寨版” 的出现，常规、善意的使用都没啥问题的，放心吧！

如果你只是参考了一小段代码，署个名就行啦，不用担心。
如果对具体细节有疑问，欢迎在 https://github.com/Hex-Dragon/PCL2/discussions/new?category=%E6%8F%90%E9%97%AE 发帖询问！

多谢大家啦！
""";

    /// <summary>仓库根 LICENSE.Core：PCL.Neo.Core 的 MIT 许可证（原文）。</summary>
    public const string CoreMit = """
MIT License

Copyright (c) 2025 PCL-Community

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
""";

    /// <summary>第三方开源组件与许可证入口。不臆测未核实的条款，统一指向上游仓库。</summary>
    public const string ThirdParty = """
O4 基于以下开源项目构建，感谢各位作者与贡献者。

· PCL / PCL2（Plain Craft Launcher）
  上游：github.com/Hex-Dragon/PCL2
  本启动器的设计与部分实现参考自 PCL，使用方式见上方「PCL 使用指南」。

· PCL.Neo / PCL.Neo.Core
  上游：github.com/PCL-Community/PCL.Neo
  Core 部分采用 MIT 许可证，全文见上方「PCL.Neo.Core · MIT」。

· EasyTier（内置陶瓦联机核心 easytier-core）
  上游：github.com/EasyTier/EasyTier
  随本程序内置的二进制来自该项目发布的 macOS 版本；具体许可证与源码以上游仓库为准。

· Avalonia 11.3.10（跨平台 UI 框架，MIT）
  上游：github.com/AvaloniaUI/Avalonia

· CommunityToolkit.Mvvm 8.4.0（MVVM 基础库，MIT）
  上游：github.com/CommunityToolkit/dotnet

· Microsoft.Extensions.DependencyInjection / .NET 10 运行时（MIT）
  上游：github.com/dotnet/runtime

· 本工程自带 C++ 核心 pclcli / pclmcp / pclcpp
  源码位于与本启动器同级的 pclcpp 目录，随本程序一起构建与分发。

· 其余 NuGet 依赖（Avalonia.Themes.Fluent、SkiaSharp、System.Reactive、
  LZMA-SDK、Tomlyn、Xaml.Behaviors.Avalonia 等）
  各自许可证见对应 NuGet 包内附带的 LICENSE 或其项目仓库。

· 数据与网络服务
  版本清单来自 Mojang 官方源与 BMCLAPI 镜像；模组与资源信息来自 Modrinth。
  这些服务不属于本程序代码，其可用性与条款由各自服务方决定。
""";

    /// <summary>功能与服务说明（对应 11 项提纲里的「功能和服务协议」）。</summary>
    public const string ServiceNote = """
· O4 是本地源码构建的第三方 Minecraft 启动器，不是 Mojang / Microsoft 官方产品；
  使用 Java 版 Minecraft 需要你自行拥有正版账号。

· 下载、安装、联机与调试功能均在本机运行；网络端口调试桥只监听 127.0.0.1:7322，
  外网无法访问，可在「设置 → 后台设置」随时关闭。

· 陶瓦联机基于开源 EasyTier 提供异地组网能力，房间号由使用者自行创建与分享；
  请遵守所加入服务器、模组与联机房间的规则。

· 本程序按「现状」提供，不对游戏存档、模组、第三方服务器或联机行为负责；
  使用第三方内容产生的风险与后果由使用者自行承担。
""";
}
