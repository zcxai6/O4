# O4 · 9a / 9c / A 批次补完 / C 批次 代码审查记录

> 日期：2026-11-05
> **本轮是用户要求「后续这几次不再使用 OCR」之前的最后一次审查。**结果仅归档，不据此扩大代码改动范围。
> 命令：`ocr review --audience agent --exclude <53 个非本轮文件>`（先 `--preview` 确认 `Will review (7)`）
> 范围：7 个文件；结果：26 条 findings；耗时 9m19s。
> 原始输出：`O4_代码审查记录_9a9c_AC批次_原始输出.txt`（同目录，英文原文 390 行）。

## 0. 修复结果（2026-11-05 追加）

用户确认的修复口径：**本轮引入 / 强相关的约 8 条 + 2 条既有安全高危**，约 16 条更早代码的既有问题（Java 路径 / App 生命周期 / 测试等）不在本次范围。以下各节保留审查当时的判定，实际修复以本节为准。

| # | 位置 | 修复方式 |
| --- | --- | --- |
| 1 | `DownloadManager.cs:188` | `RunAsync` 把状态检查移进 `try`：附加 CTS 后若 `State != Queued` 直接 return，`finally` 照常释放并发槽，已取消任务不会再跑 |
| 2 | `DownloadManager.cs:85-91` | `BackgroundDownload.Cancel()` 的 `cts.Cancel()` 包 `try/catch ObjectDisposedException`，避免与 `RunAsync` 收尾竞态崩在 UI 线程 |
| 3 | `DownloadManager.cs:184-188` | 类注释改为如实描述（进度由下载页回调回写、`State` 由调度器维护） |
| 4 | `DownloadManager.cs:215-220` | `_pending` 改可重建队列，新增 `DropPending()`，`Cancel` / `Remove` 时把条目从排队队列剔除，不再占位 |
| 5 | `OnlineSubViewModel.cs:55-59` | `CreateRoom` / `JoinRoom` 加 `CanExecute = nameof(CanOperateRoom)`（已连接时禁用），状态变化时 `NotifyCanExecuteChanged()`，避免 `StartCore` 先杀掉现有隧道 |
| 6 | `OnlineSubViewModel.cs:24` | `TaowaIsNotConfigured` 初值改 `true`，核心缺失时「未就绪」能正确上红 |
| 7 | `OnlineViewModel.cs:11-15` + `OnlineView.axaml` | 删 `Id` / `IsHeader` / `IsGroupEnd` / `Interactive` 与对应的 `IsVisible` 绑定，`Select` 简化为单分类直接赋值 |
| 8 | `TaowaService.cs:101-102` | 房间号为空 / 非法时若已在 `Connected` / `Connecting` 则**不改 State**，只给提示，避免「离开房间」按钮消失而核心仍在跑 |
| 9 | `TaowaService.cs:98`（security high） | `JoinRoom` 加 `IsValidRoomCode`（1–32 位 ASCII 字母数字）；`StartCore` 改 `ProcessStartInfo.ArgumentList.Add(...)` 逐项传参，不再拼 `Arguments` 字符串；房间号输入框加 `MaxLength="32"` |
| 10 | `TaowaService.cs:189`（security high） | 删 `System.Random`，改用 `RandomNumberGenerator.GetInt32`；房间号 6 位 → **12 位**（32 字符表，约 60 bit），虚拟 IP 生成同样换成加密随机 |

**验证（未使用 OCR，改用构建与产物自检）**

- `dotnet build -c Release` → 0 错误，`AVLN` / `IL3000` 计数均为 0。
- `package-mac.sh` → `package exit=0`、`ALL PACKAGED`，错误扫描为空。
- 双架构六项内容齐全、`CFBundleName=O4`、`file` 架构正确、`codesign -v` 通过。
- 启动冒烟：新 `.app` 能启动到写日志（604 / 1184 ms，稳态与修复前同量级）。
- 回滚点：`/tmp/o4-before-ocr-fixes/` 保存了修复前的两个 `.app`。

**未修（约 16 条既有问题）**：`TaowaService.cs:229-233` 核心退出后状态不复位与 `Exited` 读已 Dispose 的 Process、`SetupSubViewModel.cs:365-371` Java 路径被重置、`LauncherSettings` 定时器 / 配置读取、`App.axaml.cs` 调试桥 teardown、`StringBuilder` 加锁、虚拟 IP 策略、补单元测试等。计划在第 9(b) 批动 `DownloadManager` / `TaowaService` 生命周期与独立安全专项时处理。

> 兼容性说明：房间号加长到 12 位后，旧的 6 位房间号仍在 1–32 位校验范围内，可继续加入。

## 1. 审查范围（7 个文件）

`App.axaml.cs`、`ViewModels/Online/OnlineSubViewModel.cs`、`ViewModels/Online/OnlineViewModel.cs`、`Services/DownloadManager.cs`、`Services/LauncherSettings.cs`、`Services/TaowaService.cs`、`ViewModels/Setup/SetupSubViewModel.cs`。

默认全工作区是 40 个文件 / +8461 行（历史改造都未提交），用 `--exclude` 收敛到本轮 7 个文件，避免淹没本轮改动。

## 2. 分级统计

| 等级 | 条数 |
| --- | --- |
| security · high | 2 |
| bug · high | 3 |
| bug · medium | 12 |
| bug · low | 2 |
| performance · medium | 1 |
| performance · low | 3 |
| maintainability · low | 1 |
| test · low | 2 |
| **合计** | **26** |

## 3. 关键判定：绝大多数是既有问题

审查器把整份文件当新代码审（这些文件在 git 里多为 `[A]` 新增或 `[M]` 大改），结论与上一轮《`O4_代码审查记录_A批次.md`》一致：

- 上一轮已记录的既有问题本轮复现：`SetupSubViewModel.cs:365-371` 用户显式选的 Java 路径被静默重置（上轮记 critical）、`LauncherSettings.cs:94-97` 读失败被吞后用默认值覆盖配置、`App.axaml.cs:72` 调试桥 fire-and-forget 无 teardown、Linux 配置路径等。
- `TaowaService` 的 10 条里绝大多数来自更早的「陶瓦联机」功能，本轮只改了状态文案。

## 4. 本轮引入 / 与本轮改动强相关（审查当时判定；**已修复，见第 0 节**）

| 位置 | 等级 | 问题 | 归属 |
| --- | --- | --- | --- |
| `DownloadManager.cs:188` | bug · medium | `Pump()` 出队后、附加 CTS 前若被取消，仍会把任务翻回 `Active` 并跑完、继续写文件 | A 补完队列 |
| `DownloadManager.cs:85-91` | bug · low | CTS 释放与 `Cancel()` 竞态，`cts.Cancel()` 可能抛 `ObjectDisposedException`（UI 线程命令无异常处理） | A 补完队列 |
| `DownloadManager.cs:184-188` | bug · medium | 类注释声称「进度/状态由工作线程经 UI 线程回写」，与实现不符 | A 补完 |
| `DownloadManager.cs:215-220` | performance · low | 取消 `Queued` 项只改状态，不从队列移除 | A 补完 |
| `OnlineSubViewModel.cs:55-59` | bug · medium | 已连接时点「创建房间 / 加入房间」不检查状态，`StartCore` 会先 `StopCore()` 静默杀掉现有隧道且无提示 | C 批次重写 |
| `OnlineSubViewModel.cs:24` | bug · low | `TaowaIsNotConfigured` 初值 false，核心缺失时等値赋值不触发 `OnTaowaStateChanged`，「未就绪」不上红 | C 批次 |
| `OnlineViewModel.cs:11-15` | maintainability · low | 删到只剩 1 个 tab 后残留 `Id` / `IsHeader` / `IsGroupEnd` 与 `Select` 里的 foreach | C 批次死代码 |

## 5. 既有高危（审查当时判定；其中 2 条安全项已修复，见第 0 节）

| 位置 | 等级 | 问题 |
| --- | --- | --- |
| `TaowaService.cs:98` | security · high | 用户输入的房间号仅 `Trim()` 后拼进命令行字符串（`--network-name taowa-{code} --network-secret {code}`），可被参数注入覆盖 name/secret/IP；应加 `^[A-Za-z0-9]{1,32}$` 校验并改用 `ArgumentList` |
| `TaowaService.cs:189` | security · high | 6 位 `System.Random` 房间号（约 30 bit）兼作 EasyTier `--network-secret`，熵不足且明文出现在命令行 |
| `TaowaService.cs:229-233` | bug · high | 核心进程退出后 `State` 不复位，UI 仍显示已连接；`Exited` 回调读已 `Dispose` 的 `Process.ExitCode` 会抛异常 |
| `SetupSubViewModel.cs:365-371` | bug · high | 用户显式选择的 Java 路径被 `SyncSelectedJava()` 静默重置为 auto（上一轮已记录） |

## 6. 决策（审查当时；后续已被用户指令覆盖，见第 0 节）

1. 原判定「不因审查结果扩大改动范围」已被用户后续指令「把 OCR 查出的问题修了」覆盖：按「本轮 + 安全」口径落地，详见第 0 节。
2. 第 9(b) 项「退出后不留任何进程 / 优化进度速度」会动 `DownloadManager` 与 `TaowaService` 生命周期，届时一并处理剩余既有问题。
3. 两条 security high 已按用户口径修复（第 0 节 #9、#10），不再单列专项。
4. 本记录为最后一次审查记录；后续自检改用 `dotnet build` 错误扫描 + 产物校验。
