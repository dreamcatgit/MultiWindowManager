# WinMux（二次开发版）

简体中文 | [English](README.en.md)

请从该版本页面进入查看附件：[GitHub Release v0.0.0-alpha.0.4](https://github.com/dreamcatgit/MultiWindowManager/releases/tag/v0.0.0-alpha.0.4)

Windows 上的多窗格终端管理器，基于 WinMux 0.8.3 底座（.NET 10 + Avalonia 12）二次开发。
在保留原有窗格、标签、会话恢复能力的基础上，本仓库增加了**简体中文本地化**与**脚本 Tab**（把 `.ps1` / `.psm1` 拖进窗口即可创建可管理、可运行的标签页）。

## 功能概览

- 窗格 / 标签 / 堆栈布局，会话保存与恢复
- 脚本 Tab：拖拽脚本建 Tab、脚本库窗口、运行参数对话框、运行 / 停止 / 重启、运行状态徽标
- 脚本恢复后**不会自动重跑**，显示待运行状态，点 Run 才执行
- 简体中文为默认界面语言，可在设置中切换英文
- 内置更新检查已关闭（见下文「更新渠道」）

## 环境要求

| 用途 | 要求 |
| --- | --- |
| 构建 | .NET 10 SDK |
| 框架依赖运行 | .NET 10 桌面运行时 |
| 自包含 / 免安装版 | 无需预装 .NET |
| 安装包 | Inno Setup 7（`build-installer.ps1` 需要 `ISCC.exe`） |
| 脚本 | PowerShell 5.1 及以上 |

本机宿主如果只装了旧版 SDK，脚本会按 [WinMux.Dotnet.ps1](scripts/WinMux.Dotnet.ps1) 的顺序解析 .NET 10：

1. 显式传入的 `-DotnetRoot`；
2. 环境变量 `DOTNET_ROOT`（其中须有 10.x 运行时）；
3. `PATH` 上的 `dotnet`（须带 10.x SDK）；
4. 本地缓存目录，默认 `C:\Users\Administrator\.cache\dotnet10`（其他账号请用 `-DotnetRoot` 指定）。

## 产品配置

在根目录的 [Product.props](Product.props) 设置显示名称、版本和图标。

| 参数 | 用途 |
| --- | --- |
| `WinMuxDisplayName` | 应用默认窗口标题、关于页、可执行文件产品名称和安装程序显示名称 |
| `WinMuxProductVersion` | 固定版本，例如 `1.2.3` 或 `1.2.3-beta.1`。留空则由 MinVer 根据 Git 标签计算 |
| `WinMuxIconPath` | 可执行文件和安装程序的 ICO 图标 |
| `WinMuxLogoPath` | 标题栏和关于页显示的 PNG 图标 |

仓库内资源路径可写成 `$(MSBuildThisFileDirectory)assets/文件名`。修改配置后重新构建或打包。程序文件名、安装 ID 和会话数据路径使用稳定的 WinMux 标识。

## 目录结构

```text
run_dev.ps1                     开发入口（默认 dotnet watch 热重载）
Product.props                   版本、名称和图标配置
Directory.Build.props          解决方案共享的 MSBuild 设置
global.json                    固定 .NET SDK 版本
assets/                        图标资源和生成脚本
release-github.ps1              本地私有发布脚本（已加入 .gitignore，不上传公开仓库）
run.cmd / publish.cmd           双击即可运行的批处理包装（调用 scripts\ 下的脚本）
scripts/                        构建、运行、打包、验收脚本与夹具
installer/                      安装器源文件（WinMux.iss）
examples/                       示例会话（cmd-and-explorer.toml 等）
website/                        静态网站（GitHub Pages 源文件）
artifacts/                      生成物：开发数据 dev-data、便携包 portable、验收数据
dist/                           发布产物：发布目录、ZIP、setup.exe
src/
  WinMux.slnx                   解决方案
  WinMux.Shell/                 桌面外壳（Avalonia）
  WinMux.Core/                  平台无关领域逻辑（禁止 Process / P-Invoke）
  WinMux.Panes/                 窗格运行时与提供者
  WinMux.PaneHost/              外部程序宿主（独立进程，绝不 SetParent 进主窗口）
  WinMux.Cli/                   wmux 命令行
  WinMux.Platform*/             Win32 与平台适配层
  WinMux.Pty/                   ConPTY
  WinMux.Terminal/              终端仿真
  *.Tests/                      各层测试
```

## 快速开始

```powershell
# 项目根：开发模式，保存 C# 后热重载，Ctrl+C 停止
.\run_dev.ps1

# 只构建并启动一次
.\run_dev.ps1 -NoWatch

# 用已构建产物启动（产物比源码旧会被拦下）
.\run_dev.ps1 -NoBuild

# 指定独立数据目录，反复试设置和语言切换不会弄脏真实配置
.\run_dev.ps1 -DataDirectory .\artifacts\my-data

# 打开指定会话用一次性入口（run_dev 不提供 -Session）
.\scripts\run.ps1 -Session .\examples\cmd-and-explorer.toml
```

一次性启动也可以直接用 `scripts/run.ps1`：

```powershell
.\scripts\run.ps1                                   # Release 构建并启动
.\scripts\run.ps1 -NoBuild -Wait                    # 不构建，等窗口关闭并回显退出码
.\scripts\run.ps1 -Session .\examples\tabs-and-splits.toml
```

## 脚本一览

构建、运行、打包与验收脚本位于项目根的 `scripts/`；`run_dev.ps1` 与私有发布脚本 `release-github.ps1` 位于项目根。

| 脚本 | 作用 |
| --- | --- |
| `run_dev.ps1` | 开发入口。Debug 默认使用 `dotnet watch` 热重载；数据默认 `<根>\artifacts\dev-data` |
| `run.ps1` | 构建并启动。默认 Release；解析 .NET 10 并注入子进程 |
| `publish.ps1` | 生成带版本号的发布目录与 ZIP（框架依赖，或 `-SelfContained`） |
| `package-portable.ps1` | 生成免安装版：自带运行时、数据随文件夹、ZIP + SHA256 + 解包回读校验 |
| `build-installer.ps1` | 用 Inno Setup 把发布目录打成 `setup.exe` |
| `install-inno-setup.ps1` | 下载并校验固定版本的 Inno Setup（便携安装，不写注册表） |
| `test-installer.ps1` | 静默安装到临时目录、核对注册信息、再卸载，验证安装包承诺 |
| `script-tab-acceptance.ps1` | 脚本 Tab 的人工验收驱动（分组引导 + 夹具） |
| `third-party-notices.ps1` | 汇总第三方许可与声明 |
| `verify-mixed-dpi.ps1` | 混合 DPI 场景验证 |
| `phase2-demo.ps1` / `phase3-demo.ps1` / `phase4-demo.ps1` | 分阶段功能演示 |
| `WinMux.Dotnet.ps1` | 被 dot-source 的 .NET 10 解析函数，不单独运行 |

### 常用参数

```powershell
# run_dev.ps1
-Configuration Debug|Release   默认 Debug
-NoBuild                       跳过构建（产物较旧会直接报错）
-Wait                          等窗口关闭并回显退出码
-NoWatch                       只构建启动一次（Release / NoBuild / Wait 自动走一次性模式）
-NoPause                       自动化调用时跳过退出前的回车
-DataDirectory <目录>          隔离数据目录
-DotnetRoot <目录>             指定 .NET 10 目录

# run.ps1
-Configuration Release|Debug   默认 Release
-Session <toml>                打开指定会话
-DataDirectory <目录>          默认 <根>\artifacts\dev-data
-NoBuild                       使用已构建产物
-InPlace                       直接写回 examples 下的会话文件
-Wait                          阻塞到窗口关闭
-DotnetRoot <目录>             指定 .NET 10 目录

# publish.ps1
-Configuration Release|Debug
-Destination <目录>            默认 dist\WinMux-<版本>-win-x64
-SelfContained                 自带运行时
-NoArchive                     只要文件夹，不要 ZIP
-NoReadyToRun                  关闭 ReadyToRun（启动稍慢）
-Offline                       离线：忽略不可达源、关闭审计与 ReadyToRun

# package-portable.ps1
-Configuration Release|Debug
-Destination <目录>            默认 artifacts\portable\WinMux-<版本>-portable-win-x64
-NoArchive                     只要文件夹
-Offline                       离线打包
```

> 防闪退约定：面向人工的脚本（`package-portable.ps1`、`release-github.ps1`、`script-tab-acceptance.ps1`、各 demo）结束前一定会等待手动回车，其中 `package-portable.ps1` 与 `release-github.ps1` 可用 `-NoPause` 跳过；`run.ps1` / `run_dev.ps1` / `publish.ps1` 属于可被自动化调用的脚本，以退出码表达结果，不加交互暂停。

## 一键发布（release-github.ps1）

`release-github.ps1` 位于项目根目录，是本地私有的发布编排脚本（已加入 `.gitignore`，不会上传公开仓库）。
它把「提交代码 → 读版本 → 打包 → 双远端推送 → 打标签 → 上传 GitHub Release」串成一次执行，上传走 GitHub REST API，不依赖 `gh` 命令行。

**首次使用只需三步**（变量都在脚本首部的配置区）：

1. 把 `$ConfigGitHubRepoUrl` 改成自己的仓库地址（HTTPS 与 SSH 都支持）；
2. 设置令牌环境变量，脚本只读取、不落盘：

   ```powershell
   $env:GITHUB_TOKEN = 'ghp_xxxxxxxx'
   ```

3. 按需调整双推与产物开关：`$ConfigPushPrimary`、`$ConfigPrimaryRepoUrl`、`$ConfigBuildPortable`、`$ConfigBuildInstaller`。

| 变量 | 默认值 | 作用 |
| --- | --- | --- |
| `$ConfigGitHubRepoUrl` | `https://github.com/dreamcatgit/MultiWindowManager.git` | GitHub 个人仓库，必改 |
| `$ConfigGitHubRemoteName` | `github` | GitHub 远端名，缺失时自动添加，地址不一致自动对齐 |
| `$ConfigPushPrimary` | `$true` | 是否同时推内网主仓库；`$false` 时只推 GitHub |
| `$ConfigPrimaryRemoteName` | `origin` | 主仓库远端名 |
| `$ConfigPrimaryRepoUrl` | 内网地址 | 主仓库地址，已有地址不会被覆盖 |
| `$ConfigBranchName` | `master` | 发布分支 |
| `$ConfigBuildPortable` | `$true` | 打便携版 ZIP（自包含运行时 + SHA256） |
| `$ConfigBuildInstaller` | `$true` | 打安装包 EXE（Inno Setup） |
| `$ConfigAutoInstallInno` | `$true` | 缺少 `ISCC.exe` 时自动下载固定版本 |
| `$ConfigTagPrefix` | `v` | 标签前缀，标签形如 `v0.8.3` |
| `$ConfigPreRelease` | `auto` | 版本号带 `-alpha` 等后缀时自动标记预发布 |
| `$ConfigCreateGitTag` | `$true` | 创建并推送本地标签 |
| `$ConfigReplaceAssets` | `$true` | 同名 Release 可重复运行，更新说明并替换附件 |
| `$ConfigTokenEnvNames` | `GITHUB_TOKEN, GH_TOKEN` | 令牌环境变量的查找顺序 |

常用命令：

```powershell
.\release-github.ps1 -DryRun                 # 只预览：改动、版本号、产物路径、令牌是否就绪
.\release-github.ps1 -CreateRepository -UpdateRepository  # 创建仓库或同步仓库资料
.\release-github.ps1 -UpdateRepository                    # 只同步仓库描述和主题
.\release-github.ps1 -Publish                         # 完整发布
.\release-github.ps1 -Publish -SkipPackages           # 复用 dist / artifacts 中已有的同版本产物
.\release-github.ps1 -Publish -SkipUpload             # 只提交、打包、推送、打标签，不发 Release
.\release-github.ps1 -Publish -SkipPush               # 只提交、打包、上传，不推代码
.\release-github.ps1 -Publish -GitHubRepoUrl https://github.com/<你>/<仓库>.git -Message 'chore: 发布'
```

只打包、不上传时可直接调用公共脚本并改参数：

```powershell
.\scripts\publish.ps1 -SelfContained -Destination .\dist\my-build
.\scripts\package-portable.ps1 -Offline -Destination .\artifacts\portable\my-build
.\scripts\build-installer.ps1 -SourceDirectory .\dist\WinMux-<版本>-win-x64 -Iscc <ISCC.exe>
```

发布流程会在提交前自动同步 README 与两份发布说明中的配置变量表（只改默认值列，说明列保持人工撰写）。单独同步或临时关闭：

```powershell
.\release-github.ps1 -UpdateDocs      # 只同步文档，不提交、不打包、不推送
.\release-github.ps1 -Publish -NoDocsUpdate    # 本次发布跳过文档同步
```

完整的变量逐项说明、参数覆盖表、打包配方与常见问题见：
[中文说明](docs/发布脚本配置与打包说明.md) · [English guide](docs/release-script-guide.md)

## 打包

### 1. 发布目录（dist）

```powershell
.\scripts\publish.ps1                    # 框架依赖
.\scripts\publish.ps1 -SelfContained     # 自带运行时
```

产物：`dist\WinMux-<版本>-win-x64\` 与同名 `.zip`。目录是**平铺**的，`WinMux.PaneHost.exe` 必须与 `WinMux.exe` 并排，壳层按这个位置查找它。框架依赖版需要目标机安装 .NET 10 桌面运行时。

### 2. 免安装（便携）包

```powershell
.\scripts\package-portable.ps1              # 联网环境
.\scripts\package-portable.ps1 -Offline     # 离线机器
.\scripts\package-portable.ps1 -NoArchive   # 只出文件夹
```

产物在 `artifacts\portable\`：便携文件夹、ZIP、`.zip.sha256.txt`。脚本保证三件事：

- **自带运行时**：自包含发布，并实际检查 `coreclr.dll` / `hostfxr.dll` / `hostpolicy.dll` 是否存在；
- **数据不外溢**：`WinMux-Portable.cmd` 设置 `WINMUX_DATA_DIR=%~dp0data` 后启动，设置、会话、脚本库随文件夹移动；因处于隔离数据目录，WinMux 会跳过注册表写入；
- **可核对**：生成 SHA256，并解包回读确认启动器与主程序确实在包里。

发布流程复用 `publish.ps1`，便携脚本只补便携所需部分。压缩阶段若遇到刚发布文件被占用（常见于杀毒扫描），会自动重试。

### 3. 安装包（setup.exe）

```powershell
.\scripts\publish.ps1
.\scripts\build-installer.ps1 -Iscc (.\scripts\install-inno-setup.ps1 -Destination $env:TEMP\inno)
.\scripts\test-installer.ps1 -Setup .\dist\WinMux-<版本>-win-x64-setup.exe
```

- 输出：`dist\WinMux-<版本>-win-x64-setup.exe`
- 安装器源文件：`installer\WinMux.iss`
- 安装为**当前用户**、不需要管理员权限；卸载会删除整个安装目录
- `test-installer.ps1` 会静默安装到临时目录、核对卸载注册表项与版本，再卸载；检测到同名 AppId 已安装时会先退出，避免破坏现有安装

### 更新渠道

本构建**关闭了内置更新检查**：`src/WinMux.Shell/Update/UpdateService.cs` 中 `Enabled = false`，启动静默检查、帮助菜单「检查更新」、关于窗口的更新区、设置中的更新分组都不会再访问网络。

原因是发布源常量仍指向上游项目 `rennerdo30/winmux`，检查只会把上游发行版当作更新提供，覆盖掉本仓库的改动。要接自己的渠道：

1. 在自己的仓库发布 release（资产命名与校验和遵循 `GitHubReleases` / `UpdateInstaller` 的既有约定）；
2. 修改 `UpdateService.cs` 中 `Links.Owner` 与 `Links.Repository`；
3. 把 `Enabled` 改回 `true`。

## 数据目录与配置

- 默认数据目录：`%APPDATA%\WinMux`
- 覆盖方式：设置环境变量 `WINMUX_DATA_DIR`
  - 开发：`<根>\artifacts\dev-data`（`run_dev.ps1` 默认）
  - 便携：`<便携目录>\data`
- 主要文件：`settings.toml`（外观、语言、更新开关等）、`session.toml`（布局与会话）、`scripts.toml`（脚本库）
- 脚本恢复后处于待运行状态，**不会自动重跑**

## 语言

界面默认简体中文（`zh-hans`）。设置 → 语言可选「简体中文 / English」；保存后新开窗口立即使用新语言，整个界面需重启 WinMux 生效。

## 脚本 Tab

- 把 `.ps1` / `.psm1` 拖到窗口内任意窗格即可创建 Tab（落在哪个窗格就加入该堆栈）
- `.psm1` 以 `Import-Module '<路径>'` 方式加载，函数留在 `-NoExit` 会话中；模块**不会**转发运行参数
- 从文件浏览器内部发起的拖拽保持原有「复制 / 移动文件」语义，不会创建 Tab
- 拖到嵌入了外部程序的窗格上无效：那里覆盖的是独立的 `WinMux.PaneHost` 原生窗口，事件到不了壳层（架构性限制）
- 命令行：`wmux script list` 查看脚本库，`wmux script import <路径...>` 支持多文件与失败汇总，`wmux script run|stop|restart` 作用于活动窗口

验收脚本：

```powershell
.\scripts\script-tab-acceptance.ps1 -NoBuild -Configuration Release
```

## 测试

```powershell
$env:DOTNET_ROOT = 'C:\Users\Administrator\.cache\dotnet10'
$env:AVALONIA_TELEMETRY_OPTOUT = '1'
dotnet test .\src\WinMux.slnx -c Release -p:NuGetAudit=false
```

已知基线失败：`WinMux.Shell.Tests.PinnedTabTests` 的两项用例（Headless 下点击命中问题），与业务改动无关。

## 常见问题

**构建报 `MSB4018`，或新增测试"消失"、总数不增长**

Avalonia 的 `AvaloniaStatsTask` 会尝试写遥测日志，沙箱或受限权限下失败会中断构建并留下旧程序集。先设置：

```powershell
$env:AVALONIA_TELEMETRY_OPTOUT = '1'
```

**提示需要 .NET 10，但系统只有 .NET 9**

用项目根或 `scripts/` 下的脚本启动，它们会解析并注入 .NET 10。自定义安装位置时传 `-DotnetRoot`。`WinMux.Dotnet.ps1` 的最后回退目录默认是本机的 `C:\Users\Administrator\.cache\dotnet10`，其他账号需要显式指定。

**`-NoBuild` 后界面像没更新**

`run_dev.ps1` 会检测"产物比源码旧"并直接报错；`run.ps1` 不做这项检查，改动后请去掉 `-NoBuild`。

**版本号总是 `0.0.0-alpha.0`**

本仓库还没有任何 `v*` 标签，MinVer 没有标签可依据，只能回退默认版本。打一个标签（如 `git tag v0.9.0`）后，发布目录名、ZIP 名与安装包版本都会变得正确。

**离线打包报 `NU1301`**

加 `-Offline`：忽略不可达包源、关闭漏洞审计，并关闭需要下载 crossgen2 的 ReadyToRun。

**拖放脚本没有反应**

1. 确认落点不是嵌入了外部程序的窗格（该窗格由独立原生窗口覆盖）；
2. 若系统开启了 UAC 且 WinMux 以管理员身份运行，Windows 会静默拒绝从资源管理器拖入的文件，请用普通权限启动；
3. 从文件浏览器内部拖拽文件是「移动 / 复制」语义，不会建 Tab。

## 许可

本项目派生自 MIT 许可的 WinMux 底座。打包产物会包含 `THIRD-PARTY-NOTICES.txt`；第三方组件的许可与声明由 `scripts/third-party-notices.ps1` 汇总。
