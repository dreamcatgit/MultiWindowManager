<#
.SYNOPSIS
    WinMux 脚本 Tab 的人工验收流程 (P0-P3 的 GUI 运行时项).

.DESCRIPTION
    本脚本不替代单元测试, 只覆盖无头测试无法证明的 GUI 行为:
    拖放建 Tab, Tab 徽标, 停止/重启, 脚本库窗口与运行对话框, UNC 提示,
    多窗口共享, CLI 远程动作, 以及"恢复后不自动重跑"这一关键安全项.

    脚本会:
      1. 使用隔离数据目录 artifacts\script-tab-acceptance\data, 不触碰真实配置;
      2. 启动 WinMux 并逐段提示检查项, 每段结束后等待你按回车继续;
      3. 最后打印 session.toml 与 scripts.toml 作为落盘证据.

    夹具脚本位于 scripts\script-tab-fixtures\.
    任何时候按 Ctrl+C 可以中断; 正常结束前必须手动按回车, 不会自动闪退.

.EXAMPLE
    .\scripts\script-tab-acceptance.ps1

.EXAMPLE
    .\scripts\script-tab-acceptance.ps1 -NoBuild
    直接验收已构建的产物.
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',

    # 跳过构建, 直接使用已有产物.
    [switch]$NoBuild
)

$ErrorActionPreference = 'Stop'

$repo = Split-Path -Parent $PSScriptRoot
$sourceRoot = Join-Path $repo 'src'
$fixtures = Join-Path $PSScriptRoot 'script-tab-fixtures'
$dataDirectory = Join-Path $repo 'artifacts\script-tab-acceptance\data'
$executable = Join-Path $sourceRoot "WinMux.Shell\bin\x64\$Configuration\net10.0-windows\WinMux.exe"
$cli = Join-Path $sourceRoot "WinMux.Cli\bin\$Configuration\net10.0\wmux.exe"

function Write-Section {
    param([string]$Title)
    Write-Host ''
    Write-Host ('=' * 72) -ForegroundColor DarkGray
    Write-Host $Title -ForegroundColor Cyan
    Write-Host ('=' * 72) -ForegroundColor DarkGray
}

function Wait-Checkpoint {
    param([string]$Message)
    Read-Host ("[检查点] " + $Message + " 完成后按回车继续") | Out-Null
}

# ---------------------------------------------------------------------------
# 0. 环境与产物
# ---------------------------------------------------------------------------
# WinMux 目标是 net10.0: 构建要 SDK, 启动要运行时. 与 run.ps1 共用同一套解析规则,
# 避免两处各写一份回退逻辑.
. (Join-Path $PSScriptRoot 'WinMux.Dotnet.ps1')
$dotnetDirectory = Resolve-WinMuxDotnetRoot
$dotnetExe = Join-Path $dotnetDirectory 'dotnet.exe'
$env:DOTNET_ROOT = $dotnetDirectory

if (-not $NoBuild) {
    Write-Host '正在构建解决方案...' -ForegroundColor Gray
    & $dotnetExe build (Join-Path $sourceRoot 'WinMux.slnx') -c $Configuration -v:q --nologo
    if ($LASTEXITCODE -ne 0) { throw "构建失败, 退出码 $LASTEXITCODE." }
}

if (-not (Test-Path -LiteralPath $executable)) {
    throw "未找到 WinMux.exe: $executable. 去掉 -NoBuild 重新运行."
}
if (-not (Test-Path -LiteralPath (Join-Path (Split-Path -Parent $executable) 'WinMux.PaneHost.exe'))) {
    throw 'WinMux.exe 旁边缺少 WinMux.PaneHost.exe, 请重新完整构建.'
}
if (-not (Test-Path -LiteralPath $cli)) {
    Write-Host "提示: 未找到 wmux.exe, CLI 相关步骤将被跳过: $cli" -ForegroundColor Yellow
    $cli = $null
}

# -NoBuild 直接用已有产物. 产物比源码旧时, 界面会停在旧版本(例如本地化之前的英文界面),
# 而且看起来像"改动没生效". 这种误判代价很高, 所以这里直接拦下来, 而不是让它悄悄启动.
if ($NoBuild) {
    $newestSource = Get-ChildItem (Join-Path $sourceRoot 'WinMux.Shell') -Recurse -Filter *.cs |
        Where-Object { $_.FullName -notmatch '[\\/](obj|bin)[\\/]' } |
        Sort-Object LastWriteTime -Descending |
        Select-Object -First 1
    $builtAt = (Get-Item -LiteralPath $executable).LastWriteTime
    if ($newestSource -and $builtAt -lt $newestSource.LastWriteTime) {
        throw ("产物比源码旧: {0:HH:mm} 构建, 但 {1} 改于 {2:HH:mm}. " +
            "去掉 -NoBuild 重新构建设置, 或先运行根目录的 run_dev.ps1." -f
            $builtAt, $newestSource.Name, $newestSource.LastWriteTime)
    }
}

New-Item -ItemType Directory -Path $dataDirectory -Force | Out-Null
$env:WINMUX_DATA_DIR = $dataDirectory

# ---------------------------------------------------------------------------
# 1. 夹具清单
# ---------------------------------------------------------------------------
$fixtureNames = @(
    '01-exit-ok.ps1',
    '02-exit-fail.ps1',
    '03-slow-loop.ps1',
    '04-args-echo.ps1',
    '05-with space.ps1',
    'tools-demo.psm1'
)
foreach ($name in $fixtureNames) {
    $path = Join-Path $fixtures $name
    if (-not (Test-Path -LiteralPath $path)) { throw "缺少验收夹具: $path" }
}

Write-Section 'WinMux 脚本 Tab 人工验收'
Write-Host "可执行文件: $executable"
Write-Host "隔离数据:   $dataDirectory"
Write-Host "夹具目录:   $fixtures"
Write-Host ''
Write-Host '开始前请确认: 本机装有 pwsh 7 或 Windows PowerShell 5.1.' -ForegroundColor Gray
Write-Host '每一步都在 WinMux 窗口里操作, 完成后回到本窗口按回车继续.' -ForegroundColor Gray
Wait-Checkpoint '阅读完上述说明'

$process = Start-Process -FilePath $executable -PassThru
Write-Host "已启动 WinMux, 进程号 $($process.Id)." -ForegroundColor Green
Start-Sleep -Seconds 3

# ---------------------------------------------------------------------------
# A. 工具栏入口
# ---------------------------------------------------------------------------
Write-Section 'A. 工具栏入口'
Write-Host '检查: 工具栏应能看到 Scripts, Stop, Restart 三个按钮.'
Write-Host '检查: 命令面板里能搜到 Show Scripts / Stop Script / Restart Script.'
Wait-Checkpoint 'A 组三个工具栏按钮与命令面板条目'

# ---------------------------------------------------------------------------
# B. 拖放建 Tab
# ---------------------------------------------------------------------------
Write-Section 'B. 拖放建 Tab'
Write-Host '把下列文件从资源管理器拖到 WinMux 窗口画布上, 每个都应新建一个 Tab:'
Write-Host "  1) $fixtures\01-exit-ok.ps1"
Write-Host "  2) $fixtures\05-with space.ps1    (标题应正常, 路径含空格不截断)"
Write-Host "  3) $fixtures\tools-demo.psm1      (P3: 模块也应被接受并建 Tab)"
Write-Host ''
Write-Host '再试两项过滤规则:'
Write-Host '  4) 同时拖入多个文件, 其中夹一个 .txt, 应只接受脚本.'
Write-Host '  5) 把脚本拖到一个空的 Pane 上, 应原位替换该 Pane, 而不是新增 Tab.'
Wait-Checkpoint 'B 组拖放结果'

# ---------------------------------------------------------------------------
# C. Tab 徽标
# ---------------------------------------------------------------------------
Write-Section 'C. Tab 徽标 (running / exit N)'
Write-Host '1) 在 01-exit-ok 的 Tab 里, 徽标应为 running (强调色).'
Write-Host '2) 在该 Pane 内按回车, 进程退出, 徽标应变为 exit 0 (绿色).'
Write-Host '3) 拖入 02-exit-fail.ps1, 按回车, 徽标应变为 exit 3 (红色).'
Write-Host '4) 双击该 Tab 或右键关闭后, 徽标不应残留给其它 Tab.'
Wait-Checkpoint 'C 组徽标显示'

# ---------------------------------------------------------------------------
# D. 停止与重启
# ---------------------------------------------------------------------------
Write-Section 'D. 停止与重启'
Write-Host '1) 拖入 03-slow-loop.ps1, 徽标为 running, 每秒打印一行.'
Write-Host '2) 点工具栏 Stop (或在 Pane 内按 Ctrl+C), 进程停止, 徽标变为退出码.'
Write-Host '3) 点工具栏 Restart, 应在同一 Tab 原位重跑, 标题与位置保持不变.'
Write-Host '4) 在命令面板执行 Stop Script / Restart Script, 行为与工具栏一致.'
Write-Host '5) 对没有进程的普通终端执行 Stop, 应给出提示而不是崩溃.'
Wait-Checkpoint 'D 组停止与重启'

# ---------------------------------------------------------------------------
# E. 脚本库窗口与运行对话框
# ---------------------------------------------------------------------------
Write-Section 'E. 脚本库窗口与运行对话框'
Write-Host '1) 点工具栏 Scripts, 打开脚本库; 再次点击不应重复开第二个窗口.'
Write-Host '2) Add file 导入 01-exit-ok.ps1 与 04-args-echo.ps1.'
Write-Host '3) 用搜索框输入关键字, 列表应实时过滤; 分组列应展示分组名.'
Write-Host '4) 选中 04-args-echo 点 Run, 打开运行对话框:'
Write-Host "   参数行填:  alpha ""beta gamma"" `$HOME"
Write-Host '   分词预览应显示 3 个 chip, 第二个是 beta gamma (含空格为一个参数).'
Write-Host '   工作目录可点 Browse 选择; Shell 下拉可选 pwsh / Windows PowerShell;'
Write-Host '   执行策略下拉含 Default / RemoteSigned / Bypass.'
Write-Host '5) 点 Cancel 应完全不运行; 点 Run 才新建 Tab 并执行.'
Write-Host '6) 运行后在 Pane 里核对: 参数个数 3, 第二项内容为 beta gamma.'
Write-Host '7) 切换窗口明暗主题, 脚本库与运行对话框的文字/边框都应清晰可读.'
Write-Host '8) 点 Remove 删除一个条目, 列表应立即刷新.'
Wait-Checkpoint 'E 组脚本库与运行对话框'

# ---------------------------------------------------------------------------
# F. UNC 工作目录提示
# ---------------------------------------------------------------------------
Write-Section 'F. UNC 工作目录提示'
Write-Host '1) 在运行对话框的工作目录里输入: \\server\share'
Write-Host '   应立即出现红色警告, 建议映射盘或改用本地目录.'
Write-Host '2) 改回本地路径 (如 C:\Windows), 警告应立即消失.'
Write-Host '3) 警告只做提示, Run 按钮仍可点击 (不应被禁用).'
Wait-Checkpoint 'F 组 UNC 提示'

# ---------------------------------------------------------------------------
# G. 多窗口与 CLI
# ---------------------------------------------------------------------------
Write-Section 'G. 多窗口共享与 CLI 远程动作'
Write-Host '1) Ctrl+Shift+N (或新建窗口命令) 打开第二个 WinMux 窗口.'
Write-Host '2) 两个窗口分别打开脚本库, 列表内容应完全一致 (共享同一份 scripts.toml).'
Write-Host '3) 回到本窗口, 执行下列命令, 观察效果应出现在当前活动的 WinMux 窗口:'
Write-Host ''
if ($cli) {
    Write-Host "   `$env:WINMUX_DATA_DIR = '$dataDirectory'" -ForegroundColor DarkCyan
    Write-Host "   & '$cli' script list" -ForegroundColor DarkCyan
    Write-Host "   & '$cli' script run 01-exit-ok" -ForegroundColor DarkCyan
    Write-Host "   & '$cli' script stop" -ForegroundColor DarkCyan
    Write-Host "   & '$cli' script restart" -ForegroundColor DarkCyan
    Write-Host ''
    Write-Host '   期望: run 在活动窗口新建 Tab; stop/restart 作用于该窗口当前焦点的 Pane.'
    Write-Host '   再执行一次 import (任选一个夹具), 已打开的脚本库应自动刷新, 无需重开窗口.'
}
else {
    Write-Host '   (本机未构建 wmux.exe, 跳过 CLI 步骤; 仅验证两个窗口的库内容一致.)' -ForegroundColor Yellow
}
Wait-Checkpoint 'G 组多窗口与 CLI'

# ---------------------------------------------------------------------------
# H. 恢复不自动重跑 (关键安全项)
# ---------------------------------------------------------------------------
Write-Section 'H. 恢复后不自动重跑 (关键安全项)'
Write-Host '1) 关闭全部 WinMux 窗口 (正常关闭, 不要强杀进程).'
Write-Host '2) 在本窗口按回车, 脚本会重新启动同一个数据目录的 WinMux.'
Wait-Checkpoint '已正常关闭所有 WinMux 窗口'

$restored = Start-Process -FilePath $executable -PassThru
Write-Host "已重新启动 WinMux, 进程号 $($restored.Id)." -ForegroundColor Green
Start-Sleep -Seconds 3

Write-Host ''
Write-Host '检查: 原先运行脚本的 Tab 恢复后应处于"待运行"状态, 显示 Run 按钮.'
Write-Host '检查: 不应有任何脚本被自动执行 (尤其 03-slow-loop 不应自己开始打印).'
Write-Host '检查: 点 Run 之后才真正启动, 且只启动被点的那一个.'
Write-Host '检查: 面板标题与拆分布局应保持, 不因脚本 Tab 而错位.'
Wait-Checkpoint 'H 组恢复不自动重跑'

# ---------------------------------------------------------------------------
# I. 落盘证据
# ---------------------------------------------------------------------------
Write-Section 'I. 落盘证据'
$sessionPath = Join-Path $dataDirectory 'session.toml'
$catalogPath = Join-Path $dataDirectory 'scripts.toml'

Write-Host "--- $sessionPath (脚本 Tab 的 extras 应含 script_path / script_id) ---" -ForegroundColor Gray
if (Test-Path -LiteralPath $sessionPath) {
    Select-String -LiteralPath $sessionPath -Pattern 'script_path|script_id|^title\s*=|^kind\s*=' |
        Select-Object -First 40 |
        ForEach-Object { Write-Host ('  ' + $_.Line.Trim()) }
}
else {
    Write-Host '  (未找到 session.toml, 可能尚未正常关闭窗口触发保存)' -ForegroundColor Yellow
}

Write-Host ''
Write-Host "--- $catalogPath (脚本库) ---" -ForegroundColor Gray
if (Test-Path -LiteralPath $catalogPath) {
    Get-Content -LiteralPath $catalogPath -TotalCount 60 | ForEach-Object { Write-Host ('  ' + $_) }
}
else {
    Write-Host '  (未找到 scripts.toml, 可能没有通过脚本库导入条目)' -ForegroundColor Yellow
}

Write-Host ''
Write-Host '验收完成后, 可按需删除整个隔离目录: ' -ForegroundColor Gray
Write-Host "  $($dataDirectory)" -ForegroundColor DarkCyan

Write-Section '验收流程结束'
Write-Host '请对照上表逐项记录结果, 失败的项连同截图和当时的 Tab 徽标一起反馈.' -ForegroundColor Green
Read-Host '按回车关闭本窗口' | Out-Null
