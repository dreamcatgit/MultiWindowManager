<#
.SYNOPSIS
    WinMux 开发调试入口，默认启用 .NET 热重载。

.DESCRIPTION
    这是日常开发入口，与发布流程分开：
      - 默认由 dotnet watch 构建并启动 Debug。保存受支持的 C# 修改后即时应用，
        无法即时应用的修改会触发重新构建和启动；
      - 数据默认落在 artifacts\dev-data，不污染 %APPDATA%\WinMux，反复试设置和语言切换不会弄脏真实配置；
      - 一次性启动由 scripts\run.ps1 处理。

    在控制台按 Ctrl+C 停止监听。正常退出或失败后默认等待回车。

.PARAMETER Configuration
    Debug 或 Release，默认 Debug。

.PARAMETER NoBuild
    跳过构建，直接启动已有产物。产物比源码旧时请先构建，否则看到的是旧界面。

.PARAMETER Wait
    一次性启动并等待 WinMux 退出，回显退出码。

.PARAMETER NoWatch
    只构建和启动一次。Release、NoBuild 和 Wait 也使用一次性模式。

.PARAMETER NoPause
    跳过退出前的回车等待，供自动化调用。

.PARAMETER DataDirectory
    隔离数据目录，默认 artifacts\dev-data。

.PARAMETER DotnetRoot
    指定 .NET 10 目录，默认由 WinMux.Dotnet.ps1 解析。

.EXAMPLE
    .\run_dev.ps1
    构建并启动 Debug，保存代码时热重载。

.EXAMPLE
    .\run_dev.ps1 -NoBuild -Wait
    跳过构建，等待窗口关闭后返回。
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',

    # 跳过构建。
    [switch]$NoBuild,

    # 等待窗口关闭后返回。
    [switch]$Wait,

    # 仅构建并启动一次。
    [switch]$NoWatch,

    # 自动化调用时跳过回车等待。
    [switch]$NoPause,

    # 隔离数据目录，默认 artifacts\dev-data。
    [string]$DataDirectory,

    # .NET 10 目录，默认自动解析。
    [string]$DotnetRoot
)

$ErrorActionPreference = 'Stop'
$exitCode = 0

try {
    $runScript = Join-Path $PSScriptRoot 'scripts\run.ps1'
    if (-not (Test-Path -LiteralPath $runScript)) {
        throw "找不到启动脚本: $runScript"
    }

    # 数据目录以项目根为准，避免"脚本在根目录、数据却藏在 src 下"的困惑。
    if (-not $DataDirectory) {
        $DataDirectory = Join-Path $PSScriptRoot 'artifacts\dev-data'
    }

    if ($Configuration -eq 'Debug' -and -not ($NoWatch -or $NoBuild -or $Wait)) {
        . (Join-Path $PSScriptRoot 'scripts\WinMux.Dotnet.ps1')
        $dotnetDirectory = Resolve-WinMuxDotnetRoot -Explicit $DotnetRoot
        $dotnetExe = Join-Path $dotnetDirectory 'dotnet.exe'
        $project = Join-Path $PSScriptRoot 'src\WinMux.Shell\WinMux.Shell.csproj'
        $watchArtifacts = Join-Path $PSScriptRoot '.test\dev-watch'
        $DataDirectory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($DataDirectory)
        New-Item -ItemType Directory -Path $DataDirectory -Force | Out-Null

        # 监听构建使用独立产物目录，避免与正在运行的一次性 Debug 实例争用文件。
        $watchEnvironment = @{
            DOTNET_ROOT = $dotnetDirectory
            WINMUX_DATA_DIR = $DataDirectory
            DOTNET_WATCH_RESTART_ON_RUDE_EDIT = '1'
        }
        $previousEnvironment = @{}
        foreach ($name in $watchEnvironment.Keys) {
            $previousEnvironment[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
        }
        Push-Location (Join-Path $PSScriptRoot 'src')
        try {
            foreach ($name in $watchEnvironment.Keys) {
                [Environment]::SetEnvironmentVariable($name, $watchEnvironment[$name], 'Process')
            }
            Write-Host "开发模式：保存 C# 代码后热重载，按 Ctrl+C 停止。数据目录：$DataDirectory"
            & $dotnetExe watch --project $project --artifacts-path $watchArtifacts run --configuration Debug
            $exitCode = $LASTEXITCODE
        }
        finally {
            Pop-Location
            foreach ($name in $previousEnvironment.Keys) {
                [Environment]::SetEnvironmentVariable($name, $previousEnvironment[$name], 'Process')
            }
        }
    }
    else {
        # -NoBuild 直接用旧产物时，改动看起来像没生效（例如界面还是英文）。这里显式拦下来。
        if ($NoBuild) {
            $executable = Join-Path $PSScriptRoot "src\WinMux.Shell\bin\x64\$Configuration\net10.0-windows\WinMux.exe"
            if (-not (Test-Path -LiteralPath $executable)) {
                throw "没有可用的产物: $executable。去掉 -NoBuild 先构建。"
            }
            $newestSource = Get-ChildItem (Join-Path $PSScriptRoot 'src\WinMux.Shell') -Recurse -Filter *.cs |
                Where-Object { $_.FullName -notmatch '[\\/](obj|bin)[\\/]' } |
                Sort-Object LastWriteTime -Descending |
                Select-Object -First 1
            $builtAt = (Get-Item -LiteralPath $executable).LastWriteTime
            if ($newestSource -and $builtAt -lt $newestSource.LastWriteTime) {
                throw ("产物比源码旧: {0:HH:mm} 构建, 但 {1} 改于 {2:HH:mm}。去掉 -NoBuild 重新构建。" -f
                    $builtAt, $newestSource.Name, $newestSource.LastWriteTime)
            }
        }

        # run.ps1 在 -Wait 分支里会 exit，直接在进程内调用会连带结束本脚本、跳过下面的等待按键。
        # 放到子进程里执行，既有唯一的启动实现，又能保住这里的退出码与防闪退。
        $shellPath = (Get-Process -Id $PID).Path
        if (-not $shellPath) { throw '无法定位当前 PowerShell 可执行文件。' }

        $childArguments = @(
            '-NoProfile',
            '-ExecutionPolicy', 'Bypass',
            '-File', $runScript,
            '-Configuration', $Configuration
        )
        if ($NoBuild) { $childArguments += '-NoBuild' }
        if ($Wait) { $childArguments += '-Wait' }
        if ($DataDirectory) { $childArguments += @('-DataDirectory', $DataDirectory) }
        if ($DotnetRoot) { $childArguments += @('-DotnetRoot', $DotnetRoot) }

        & $shellPath @childArguments
        $exitCode = $LASTEXITCODE
    }
    Write-Host "开发入口结束，退出码 $exitCode。"
}
catch {
    if ($exitCode -eq 0) { $exitCode = 1 }
    Write-Host ''
    Write-Host ("启动失败: " + $_.Exception.Message) -ForegroundColor Red
}
finally {
    # 防闪退：交互运行时成功、失败、异常都停在这里，必须手动按键才退出。
    if (-not $NoPause) {
        try {
            Read-Host '按回车退出' | Out-Null
        }
        catch [System.Management.Automation.PSInvalidOperationException] {
            Write-Host '（当前为非交互环境，跳过等待按键）'
        }
    }
}

exit $exitCode
