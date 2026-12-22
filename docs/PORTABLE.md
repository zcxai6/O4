# O4 便携版

便携版是 `便携版` 分支上的精简构建：只保留启动器必需能力，配置与正式版隔离，单包分发。

## 功能范围

保留：

- 游戏下载与安装（官方 / 镜像、加载器）
- MOD 下载与安装（Modrinth 搜索、详情、安装、本地 Mod 管理）
- 启动游戏（离线账号 / 微软账号 / 外置登录、Java 与内存设置、游戏目录）
- 补全资源文件（联网增量补全 assetIndex / objects / natives，不重下版本本体）

已删除（不是隐藏，源码与包内均不存在）：

- 联机页 / 其他页的 View 与 ViewModel、TaowaService、陶瓦内核（主导航按钮也删掉）
- 扩展功能集中页（Id 22）及其 7 项服务：实例详情、整合包、皮肤披风、模组批量更新、服务器列表、皮肤预览、自动更新
- 设置页其余分类面板（界面 / 后台 / 下载设置 / 协议 / 日志 / 检查更新 / 反馈 / 关于）；设置页只剩启动选项 / 账号 / Java 与内存 / 获取完整版
- GPU 偏好、网络调试桥（pclmcp 不打入包）
- 结果：编译警告从 75 降到 40，包体不再包含联机内核

**「获取完整版」入口**：设置页最后一项，点击打开 `https://github.com/zcxai6/O4`；
需要联机 / 扩展功能的用户自行从 GitHub 下载完整版。

## 配置隔离

`Const.AppFolderName` 与 `Const.PortableFolderName` 均为 `PCL.o4-portable`：

- macOS：`~/Library/Application Support/PCL.o4-portable/`
- Windows / Linux：启动器同目录 `PCL.o4-portable/`

便携版与正式版（正式版配置目录为 `PCL.Neo.dev` / `PCL.o4`）的设置、账号、日志互不干扰。

## macOS 打包

在 `mac-publish-assets/` 下：

```
bash package-mac-portable.sh
```

产物：

- `arm64-portable/O4-portable.app`
- `x64-portable/O4-portable.app`

脚本不会再拷入 `pclmcp` 与 `taowa/`，只带 `pclcli` + `libpcl.dylib`（C ABI）。
签名流程与正式版一致：ad-hoc `codesign --force --deep --sign -` 后 `codesign -v` 校验。

## Windows 打包（单文件）

前置：安装 7-Zip，准备好 `pclcli.exe`（由 pclcpp 在 Windows 上构建）。

```
dotnet publish PCL.Neo/PCL.Neo.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish-portable-win
```

把 `publish-portable-win` 与 `pclcli.exe` 放进同一目录，用 7-Zip 做 SFX 自解压单 exe：

```
7z a -t7z -m0=lzma2 -mx=9 -sfx o4-portable-win-x64.exe publish-portable-win/
```

运行后自解压到临时目录并启动，对外是「一个 exe」。

## Linux 打包（单文件 AppImage）

前置：`appimagetool`，准备好 Linux 版 `pclcli`（由 pclcpp 构建）。

```
dotnet publish PCL.Neo/PCL.Neo.csproj -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true -o publish-portable-linux
```

用 `linuxdeploy` 或手工组装 AppDir（把 publish 产物与 `pclcli` 放 `usr/bin/`），再：

```
appimagetool O4-portable.AppDir O4-portable-x86_64.AppImage
```

AppImage 是单文件、免安装、可放 U 盘带走，符合便携版定位。

## 验证清单

- [ ] 主导航没有「联机」「其他」入口，设置页只有三项
- [ ] 包内没有 `taowa/` 与 `pclmcp`
- [ ] 配置目录名为 `PCL.o4-portable`，与正式版互不干扰
- [ ] 能下载并安装版本、下载安装 MOD、启动游戏
- [ ] 启动不完整版本时弹窗有「补全资源文件（需联网）」，实跑能补齐缺失对象
