# PCL O4

跨平台 Minecraft 启动器，基于 Avalonia 12 / .NET 10，支持 macOS、Windows、Linux。

PCL O4 由 [PCL.Neo](https://github.com/PCL-Community/PCL.Neo)（Avalonia 跨平台分支）二次开发而来，
并参考 [PCL-CE](https://github.com/PCL-Community/PCL-CE) 的实现补齐了大量功能。
界面风格沿用 PCL2（作者：龙腾猫跃）的原生自绘控件，原生运行，自然快。

> 本仓库为**私人仓库**，不对外公开。上面的上游链接仅作来源说明，
> 项目本身与上游组织无关，问题反馈请走应用内「设置 → 反馈」。

## 技术栈

| 项 | 版本 |
|---|---|
| 框架 | Avalonia 12.1.5 |
| 运行时 | .NET 10 |
| 原生核心 | pclcpp（C++ 17，`pclcli` / `pclmcp` / C ABI `libpcl`） |
| 目标平台 | macOS（arm64 / x64）、Windows、Linux |

## 主要功能

- **启动与版本**：版本清单与安装、官方/镜像源切换、加载器整合安装（Forge / NeoForge / Fabric / Legacy Fabric / OptiFine）、内存与 Java 自动选择、启动后自动加入服务器、后台启动。
- **游戏目录兼容**：同时识别官方布局、Prism/MultiMC 风格多实例布局与混合目录，自动合并实例列表。
- **下载**：资源安装、并发可调的后台下载队列、任务取消/移除、已完成记录清理。
- **模组超市**：Modrinth 搜索/筛选/分页、详情图集、版本匹配拦截、本地 Mod 启用禁用与更新查询。
- **联机**：内置陶瓦联机（基于开源 EasyTier 的虚拟局域网），创建/加入房间、后台保活；核心缺失时可自行下载。
- **账号**：离线玩家名 + 微软账号设备码登录，统一在「设置 → 账号」。
- **界面**：PCL2 风格蓝色顶栏、主题色/背景色/字体/字号自定义、页面切换动画、卡片选中晕染。
- **诊断**：游戏崩溃日志自动分析并给出原因与建议、网络端口调试桥（127.0.0.1:7322）。
- **实例管理**：重命名、打开目录、导出 zip；安装失败自动回滚半成品版本。

## 项目文档

- [功能说明](docs/FEATURES.md) —— 当前功能、游戏目录布局兼容规则、配置存放位置。
- [功能与服务协议](docs/SERVICE_AGREEMENT.md) —— 使用条款、第三方服务、本地数据与隐私、免责与开源许可。

应用内「设置 → 关于 → 开源协议」可查看 LICENSE / LICENSE.Core 原文与第三方组件鸣谢。

## 构建

```bash
dotnet build PCL.Neo.slnx -c Release
```

macOS 双架构打包：

```bash
PATH="$HOME/.dotnet:$PATH" bash mac-publish-assets/package-mac.sh
```

## 协议

`PCL.Neo.Core` 使用 MIT license，主项目沿用上游协议；详见仓库根 `LICENSE` / `LICENSE.Core`。
