# HANDOFF — WinMux

## Where we are

**WinMux 0.8.3 is published**, from `dea0b00`, as the latest stable release:
[installer, zip and checksums](https://github.com/dreamcatgit/MultiWindowManager/releases/tag/v0.8.3).
Ordinary startup restores the saved layout without adding CMD. See
[ADR 0041](docs/adr/0041-explicit-startup-folder-intent.md).

## What just happened

**2026-12-13：** `Product.props` 扩展为产品、关于页、安装器、更新源和 GitHub 仓库资料的公共配置入口，支持按名称加载构建分档。中英文 README 均展示主界面与新建窗口截图。

**2026-12-13：** 文件浏览器工具栏改为导航、地址和系统目录选择。新建文件夹与打开终端留在右键菜单，远程连接标识继续显示。关闭确认及其他弹窗的应用提示文字按界面语言显示，启动错误会先读取语言设置。

**2026-12-13：** 根目录 `Product.props` 统一提供版本、显示名称和图标。SDK、MSBuild 共享设置和应用图标资源移到根目录，安装器读取同一套产品属性。

**2026-12-13：** 多脚本终端的输出解析在后台分块处理。隐藏标签继续接收输出并暂停重绘，失焦的可见终端降低刷新频率，重复工作目录报告合并。四路真实 Windows 伪终端的并发输出和标签切换已通过回归测试。

**2026-12-11：** 从文件浏览器运行 PowerShell 脚本时，脚本使用目录左侧的独立终端区。文件浏览器的默认标题、右键菜单和文件操作状态跟随应用语言。

**2026-12-11：** 工作目录设置、暂停脚本和不可用窗格改用共享主题配色。调整次要文字、危险按钮悬停和快捷键提示的对比度，工作目录弹窗的关闭按钮固定在可滚动正文下方。

**2026-12-11：** 免安装打包按 MinVer 版本输出。新版本使用新目录，同版本先在暂存目录验证新产物，再替换旧文件并保留便携数据。

**2026-12-11：** 修复首次直接打开 WinMux.exe 时的启动崩溃。脚本库在获取文件锁前创建数据目录，锁获取失败或取消时释放进程内信号量。

**2026-12-11：** 根目录 `run_dev.ps1` 默认使用 `dotnet watch` 启动 Debug，监听产物写入 `.test/dev-watch`。已验证监听列表、独立构建和隔离配置下的首个窗口启动。修复本地脚本拖放启动，PATH 找不到默认的 PowerShell 7 时改用系统自带的 Windows PowerShell。

**2026-11-04:** published `winmux.renner.dev`: a homepage in `website/` with an interactive layout demo and real 0.8.3 screenshots, docs at `/docs/`, a refreshed README, and credits and trademark notices. `THIRD-PARTY-NOTICES.txt` now includes the native libraries bundled in SkiaSharp and HarfBuzzSharp; the fix ships with the next release. Deploys run on GitHub-hosted `ubuntu-24.04`, because the self-hosted `ts-winmux` runner went offline (owner: public repositories use hosted runners). See `website/README.md`.

**2026-10-22:** [PR 1](https://github.com/dreamcatgit/MultiWindowManager/pull/1) fixed WM-20:
restore alone queues no terminal; `--open-directory <folder>` explicitly opens one
on cold or warm startup, and bare warm forwarding remains. Existing saved tabs stay.
[PR 2](https://github.com/dreamcatgit/MultiWindowManager/pull/2) fixed WM-21 test scheduling and
failure reporting without changing product save behavior or timing bounds.
Separate Sol and Claude reviews approved both bundles.
[Release CI 39677781999](https://github.com/dreamcatgit/MultiWindowManager/actions/runs/39677781999)
passed: **1,359 tests passed, 6 live FTP/SFTP skips**, package and installer
install/uninstall. Downloaded zip/setup SHA-256 values match checksums.txt; packaged
shell reports `0.8.3+dea0b00...`, GUI/CLI PE subsystems verified. GitHub latest API
returns stable `v0.8.3`. Local receipts: `artifacts/release-v0.8.3/`.

## The next action

Update through About WinMux, close safely and reopen repeatedly: confirm no new CMD
appears, then check an explicit folder launch. WM-20 is waiting for native owner review.

## Blocked / needs a human

`RetainedTabStripTests.Cancelled_animated_close_restores_the_retained_tab` failed once on CI (run 41793878352) and passed on re-run. It is flaky and needs a Pair Desk issue, which could not be filed on 2026-11-04 because Pair Desk was unreachable.
Native Explorer/foreground and physical mixed-DPI acceptance remain unmeasured.
Existing owner checks remain open. Installer signing still needs an owner certificate.
The patch is published; no release authorization remains outstanding.

## Do not re-do

Do not infer folder intent or remove previously saved CMD panes automatically.
Keep session errors loud, test profiles isolated, lockfiles unchanged and versioning
from MinVer tags. The failed `v0.8.2` tag is retained; no release assets were published
for it. Save acceptance tests retain 1s/200ms bounds and negative controls in an isolated
xUnit collection; report primary and cleanup failures together. CI contention causation
was not proven. Do not treat headless checks as native acceptance.
