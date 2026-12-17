<#
.SYNOPSIS
    打一个免安装（便携）版 WinMux：自带 .NET 运行时，配置随文件夹。

.DESCRIPTION
    免安装版要解决三件事，缺一件都不成立：
      1. 自带运行时：目标机没有装 .NET 也能跑，因此必须自包含发布；
      2. 数据不外溢：把 WINMUX_DATA_DIR 指向本目录的 data\，设置、会话、脚本库随文件夹移动，
         并且因为处于隔离数据目录，WinMux 会跳过"注册应用路径"这一步，不写注册表；
      3. 可核对：产出便携 ZIP 与 SHA256，并解包回读确认启动器与主程序确实在包里。

    发布本身复用 scripts\publish.ps1（自包含发布、包锁文件保护、必需文件检查、PE 子系统校验），
    本脚本只补便携所需的部分，不重复实现发布流程。

    结束时无论成功还是失败都会等待手动按回车，双击运行不会一闪而过。

.PARAMETER Configuration
    发布配置，默认 Release。

.PARAMETER Destination
    便携文件夹位置，默认 artifacts\portable\WinMux-<版本>-portable-win-x64。
    默认按版本分目录。同版本重新打包会替换产物，并保留 data。

.PARAMETER NoArchive
    只保留文件夹，不生成 ZIP、SHA256 与解包回读校验。

.PARAMETER Offline
    无法访问 nuget.org 时使用：忽略不可达源、关闭漏洞审计，并关闭 ReadyToRun
    （crossgen2 包通常需要联网下载）。便携包内容不受影响，只是启动略慢。

.PARAMETER NoPause
    跳过退出前的回车等待，供自动化调用。

.EXAMPLE
    .\scripts\package-portable.ps1

.EXAMPLE
    .\scripts\package-portable.ps1 -NoArchive
    跳过压缩，用于快速验证便携文件夹本身。

.EXAMPLE
    .\scripts\package-portable.ps1 -Offline
    离线打包：不访问网络，不做 ReadyToRun 预编译。
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    # 便携文件夹位置。默认为 artifacts\portable\WinMux-<版本>-portable-win-x64。
    [string]$Destination,

    # 跳过 ZIP、校验和与解包回读。
    [switch]$NoArchive,

    # 离线打包：忽略不可达的包源、关闭漏洞审计、关闭 ReadyToRun。
    [switch]$Offline,

    # 自动化调用时跳过回车等待。
    [switch]$NoPause
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$sourceRoot = Join-Path $repo 'src'
$shellProject = Join-Path $sourceRoot 'WinMux.Shell\WinMux.Shell.csproj'

function Move-PackageDirectory {
    param([string]$Source, [string]$Target)

    # 构建刚结束时，安全扫描可能短暂占用新 DLL。重试整体移动，避免拆散包目录。
    for ($attempt = 1; ; $attempt++) {
        try {
            [IO.Directory]::Move($Source, $Target)
            return
        }
        catch {
            if ($attempt -ge 8) { throw }
            Start-Sleep -Seconds 1
        }
    }
}

# 将已验证的新包复制到最终目录，避免新发布目录被扫描或目录句柄占用时无法重命名。
function Install-PackageDirectory {
    param([string]$Source, [string]$Target)

    $sourcePath = [IO.Path]::GetFullPath($Source).TrimEnd('\', '/')
    $targetPath = [IO.Path]::GetFullPath($Target).TrimEnd('\', '/')
    if ($sourcePath -eq $targetPath -or
        $targetPath.StartsWith($sourcePath + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or
        (Test-Path -LiteralPath $targetPath)) {
        throw "新包目标必须是独立且尚不存在的目录：$targetPath"
    }
    $sourceItem = Get-Item -LiteralPath $sourcePath -Force
    if (-not $sourceItem.PSIsContainer -or ($sourceItem.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "新包来源必须是普通目录：$sourcePath"
    }
    $entries = @(Get-ChildItem -LiteralPath $sourcePath -Recurse -Force)
    if ($entries | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }) {
        throw "新包不得包含目录链接或文件链接：$sourcePath"
    }
    New-Item -ItemType Directory -Path $targetPath -ErrorAction Stop | Out-Null
    try {
        foreach ($entry in $entries) {
            $relative = $entry.FullName.Substring($sourcePath.Length + 1)
            $targetEntry = Join-Path $targetPath $relative
            if ($entry.PSIsContainer) {
                New-Item -ItemType Directory -Path $targetEntry -Force | Out-Null
                continue
            }
            $targetParent = Split-Path -Parent $targetEntry
            New-Item -ItemType Directory -Path $targetParent -Force | Out-Null
            Copy-Item -LiteralPath $entry.FullName -Destination $targetEntry -Force
            if ((Get-FileHash -LiteralPath $entry.FullName -Algorithm SHA256).Hash -ne
                (Get-FileHash -LiteralPath $targetEntry -Algorithm SHA256).Hash) {
                throw "新包复制校验失败：$relative"
            }
        }
    }
    catch {
        # 只清理由本函数创建的精确目标；源包始终保留用于诊断和重试。
        $copyError = $_.Exception.Message
        $resolvedTarget = (Resolve-Path -LiteralPath $targetPath).ProviderPath
        if ($resolvedTarget -ne $targetPath -or
            ((Get-Item -LiteralPath $targetPath -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "复制失败且目标路径发生变化，未清理 $targetPath。原始错误：$copyError"
        }
        Remove-Item -LiteralPath $targetPath -Recurse -Force
        throw "新包复制失败：$copyError"
    }
}

$failure = $null
$stageRoot = $null
$keepStage = $false
try {
    # 本机宿主可能只有旧版 SDK；解析一次并放在 PATH 最前，供发布脚本复用。
    . (Join-Path $PSScriptRoot 'WinMux.Dotnet.ps1')
    $dotnetDirectory = Resolve-WinMuxDotnetRoot
    $dotnetExe = Join-Path $dotnetDirectory 'dotnet.exe'
    $env:DOTNET_ROOT = $dotnetDirectory
    $env:PATH = "$dotnetDirectory;$env:PATH"

    # MinVer 的警告会混进 msbuild 的 stdout, 只接受真正的版本号行;
    # 否则警告会被当成版本号拼进文件夹和压缩包名里.
    # 读版本时临时放宽 ErrorActionPreference: 调用方一旦重定向 stderr, 原生命令的警告会被
    # 当作终止错误抛出, 把一次成功的打包变成失败.
    $previousErrorAction = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $versionOutput = & $dotnetExe msbuild $shellProject -t:MinVer -getProperty:Version `
            -p:Platform=x64 -nologo 2>&1
    }
    finally {
        $ErrorActionPreference = $previousErrorAction
    }
    $version = $versionOutput |
        Where-Object { "$_" -match '^\s*\d+\.\d+\.\d+([\w.+-]*)\s*$' } |
        Select-Object -Last 1
    $version = if ($version) { "$version".Trim() } else { '' }
    if (-not $version) { throw '无法从 MSBuild 读到产品版本。' }

    $name = "WinMux-$version-portable-win-x64"
    if (-not $Destination) { $Destination = Join-Path $repo "artifacts\portable\$name" }
    $Destination = [IO.Path]::GetFullPath($Destination)
    if ($Destination -eq [IO.Path]::GetPathRoot($Destination)) {
        throw '请将打包目标设为子目录。'
    }
    $Destination = $Destination.TrimEnd('\', '/')
    $finalDestination = $Destination
    $name = Split-Path -Leaf $finalDestination
    if (Test-Path -LiteralPath $finalDestination) {
        $existing = Get-Item -LiteralPath $finalDestination -Force
        if (-not $existing.PSIsContainer -or ($existing.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "打包目标必须是普通目录：$finalDestination"
        }
        if ($name -ne "WinMux-$version-portable-win-x64") {
            $versionFile = Join-Path $finalDestination 'PORTABLE-README.txt'
            if (-not (Test-Path -LiteralPath $versionFile -PathType Leaf) -or
                (Get-Content -LiteralPath $versionFile -TotalCount 1) -ne "WinMux $version 免安装版（win-x64）") {
                throw "自定义目标已有其他内容或不同版本，请为 $version 指定新的目录：$finalDestination"
            }
        }
        Write-Host "重新打包同版本：$finalDestination" -ForegroundColor Cyan
    }

    # 用同卷暂存目录生成完整产物，便于发布成功后重命名替换。
    $parent = Split-Path -Parent $finalDestination
    $stageRoot = Join-Path $parent ('.winmux-pack-' + [guid]::NewGuid().ToString('N'))
    $Destination = Join-Path $stageRoot $name
    $backup = "$Destination.previous"

    Write-Host "正在发布自包含版本 $version（$Configuration, win-x64）..." -ForegroundColor Cyan

    # 发布、锁文件还原、必需文件与 PE 头校验都在 publish.ps1 里；失败时它 throw，由这里接住。
    $publishArguments = @{
        SelfContained = $true
        NoArchive     = $true
        Configuration = $Configuration
        Destination   = $Destination
    }
    if ($Offline) { $publishArguments['Offline'] = $true }
    & (Join-Path $PSScriptRoot 'publish.ps1') @publishArguments

    # 便携启动器：设置数据目录后拉起主程序。数据目录不存在时先建，避免首次运行失败。
    $launcherPath = Join-Path $Destination 'WinMux-Portable.cmd'
    $launcherText = @'
@echo off
rem Settings, sessions and scripts stay in the adjacent data directory.
setlocal
set "WINMUX_DATA_DIR=%~dp0data"
if not exist "%WINMUX_DATA_DIR%" mkdir "%WINMUX_DATA_DIR%"
start "" "%~dp0WinMux.exe" %*
if errorlevel 1 (
    echo.
    echo WinMux did not start. The message above says why.
    echo.
    pause
)
endlocal
'@
    # 生成脚本使用无 BOM 的 UTF-8 和 LF。
    [IO.File]::WriteAllText(
        $launcherPath, ($launcherText -replace "`r?`n", "`n"), [Text.UTF8Encoding]::new($false))

    # 文件名保持 ASCII，避免 ZIP 条目在资源管理器中解压成乱码；内容用中文。
    $portableNotePath = Join-Path $Destination 'PORTABLE-README.txt'
    $portableNote = @"
WinMux $version 免安装版（win-x64）
====================================

启动
----
  双击 WinMux-Portable.cmd。
  它先设好 WINMUX_DATA_DIR，再启动 WinMux.exe。

数据在哪
--------
  设置、会话、脚本库、profiles.toml 全部放在本文件夹的 data\ 下，
  不写注册表，也不碰 %APPDATA%\WinMux。移动或复制整个文件夹即可带走全部配置。
  注意：直接双击 WinMux.exe 会回到 %APPDATA%\WinMux，那是非便携模式。

卸载
----
  关闭 WinMux，删除整个文件夹即可。没有安装程序，也没有残留服务。

运行要求
--------
  Windows 10 x64 或更新版本。本包自带 .NET 运行时，无需另外安装 .NET。
  命令行客户端是同目录的 wmux.exe；直接运行它时也要设置 WINMUX_DATA_DIR，
  否则它读写的是 %APPDATA%\WinMux，而不是本文件夹的 data\。

与 README.txt 的差异
-------------------
  README.txt 提到"首次从该文件夹启动会在当前账户下注册 WinMux"。便携启动器设置了
  WINMUX_DATA_DIR，WinMux 会跳过这一步，因此不会写注册表。
"@
    [IO.File]::WriteAllText(
        $portableNotePath, ($portableNote -replace "`r?`n", "`r`n"), [Text.UTF8Encoding]::new($true))

    # 自包含不能靠参数声称，要看文件夹里是否真的有运行时。
    $runtimeFiles = @('coreclr.dll', 'hostfxr.dll', 'hostpolicy.dll')
    $missingRuntime = $runtimeFiles | Where-Object {
        -not (Test-Path -LiteralPath (Join-Path $Destination $_))
    }
    if ($missingRuntime) {
        throw ("发布结果不是自包含的，缺少：" + ($missingRuntime -join '、') + "。请确认 -SelfContained 生效。")
    }

    foreach ($required in @(
        'WinMux.exe', 'WinMux.PaneHost.exe', 'wmux.exe', 'WinMux-Portable.cmd', 'PORTABLE-README.txt')) {
        if (-not (Test-Path -LiteralPath (Join-Path $Destination $required))) {
            throw "便携包缺少必需文件：$required"
        }
    }

    $size = (Get-ChildItem -LiteralPath $Destination -Recurse -File |
        Measure-Object -Property Length -Sum).Sum
    Write-Host ''

    if (-not $NoArchive) {
        $archiveDirectory = Join-Path $repo 'artifacts\portable'
        New-Item -ItemType Directory -Path $archiveDirectory -Force | Out-Null
        $finalArchive = Join-Path $archiveDirectory "$name.zip"
        $archive = Join-Path $stageRoot "$name.zip"

        # 压缩文件夹本身而不是其中的 *：解压得到一个完整目录，而不是把几百个文件倒在桌面。
        # 刚发布完的 exe 可能正被杀毒软件扫描, Windows 上这很常见; 重试而不是留下半个包.
        $attempt = 0
        while ($true) {
            $attempt++
            try {
                Compress-Archive -Path $Destination -DestinationPath $archive `
                    -CompressionLevel Optimal -ErrorAction Stop
                break
            }
            catch {
                if ($attempt -ge 3) { throw }
                if (Test-Path -LiteralPath $archive) { Remove-Item -LiteralPath $archive -Force }
                Write-Host ("压缩被占用, 2 秒后重试 (第 {0} 次): {1}" -f $attempt, $_.Exception.Message) -ForegroundColor Yellow
                Start-Sleep -Seconds 2
            }
        }
        $zipSize = (Get-Item -LiteralPath $archive).Length

        # 回读确认包能打开，且关键文件确实在包里，而不是相信 Compress-Archive 的退出码。
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $zip = [IO.Compression.ZipFile]::OpenRead($archive)
        try {
            $entries = @($zip.Entries | ForEach-Object { $_.FullName })
            foreach ($expected in @('WinMux-Portable.cmd', 'WinMux.exe', 'WinMux.PaneHost.exe', 'coreclr.dll')) {
                $found = $entries | Where-Object { $_ -like "*$expected" }
                if (-not $found) { throw "ZIP 内没有找到 $expected，打包结果不完整。" }
            }
        }
        finally {
            $zip.Dispose()
        }

        $hash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash
        $hashPath = "$archive.sha256.txt"
        [IO.File]::WriteAllText($hashPath, "$hash  $name.zip`r`n", [Text.UTF8Encoding]::new($true))

    }

    $oldMoved = $false
    $newMoved = $false
    try {
        if (Test-Path -LiteralPath $finalDestination) {
            # 先整体移走旧包。如果有 DLL 被占用，只报告错误，避免逐个删除导致旧包残缺。
            Move-PackageDirectory $finalDestination $backup
            $oldMoved = $true
        }
        Install-PackageDirectory $Destination $finalDestination
        $newMoved = $true
        $oldData = Join-Path $backup 'data'
        if ($oldMoved -and (Test-Path -LiteralPath $oldData)) {
            Move-PackageDirectory $oldData (Join-Path $finalDestination 'data')
        }
    }
    catch {
        $replaceError = $_.Exception.Message
        try {
            if ($newMoved) {
                # 新包来源仍在暂存区，仅移走已安装的新包，恢复旧包前不删除任何用户数据。
                Move-PackageDirectory $finalDestination (Join-Path $stageRoot "$name.failed")
            }
            if ($oldMoved) { Move-PackageDirectory $backup $finalDestination }
        }
        catch {
            $keepStage = $true
            throw "替换失败，自动恢复未完成。请保留暂存目录 $stageRoot。原始错误：$replaceError"
        }
        $keepStage = $true
        throw "无法替换 $finalDestination，旧包已保留或恢复。新包暂存于 $Destination。若旧包被占用，请关闭对应程序后重试。详细错误：$replaceError"
    }
    Write-Host ("便携文件夹：{0}（{1} MB）" -f $finalDestination, [math]::Round($size / 1MB, 1)) -ForegroundColor Green
    if (-not $NoArchive) {
        Move-Item -LiteralPath $archive -Destination $finalArchive -Force
        Move-Item -LiteralPath $hashPath -Destination "$finalArchive.sha256.txt" -Force
        Write-Host ("便携压缩包：{0}（{1} MB）" -f $finalArchive, [math]::Round($zipSize / 1MB, 1)) -ForegroundColor Green
        Write-Host ("SHA256：{0}" -f $hash)
        Write-Host ("校验文件：{0}" -f "$finalArchive.sha256.txt")
    }

    Write-Host ''
    if ($NoArchive) {
        Write-Host '请在上述文件夹内双击 WinMux-Portable.cmd。' -ForegroundColor Green
    }
    else {
        Write-Host '发给别人时只需要压缩包：解压后双击 WinMux-Portable.cmd。' -ForegroundColor Green
    }
}
catch {
    $failure = $_
    # 失败时保留发布结果，避免替换或压缩错误导致完整新包被清除。
    $keepStage = $true
    Write-Host ''
    Write-Host ("打包失败：" + $_.Exception.Message) -ForegroundColor Red
}
finally {
    if ($stageRoot -and -not $keepStage -and (Test-Path -LiteralPath $stageRoot)) {
        try {
            $resolvedStage = (Resolve-Path -LiteralPath $stageRoot).ProviderPath
            if ($resolvedStage -ne $stageRoot -or (Split-Path -Parent $resolvedStage) -ne $parent) {
                throw "暂存路径不匹配：$resolvedStage"
            }
            Remove-Item -LiteralPath $resolvedStage -Recurse -Force
        }
        catch {
            Write-Warning "无法清理暂存目录 $stageRoot：$($_.Exception.Message)"
        }
    }
    # 防闪退：交互运行时成功、失败、异常都停在这里，必须手动按键才退出。
    # 非交互宿主没有控制台，按键无从谈起，因此只跳过等待，不能让脚本再抛一次异常。
    if (-not $NoPause) {
        try {
            Read-Host '按回车退出' | Out-Null
        }
        catch [System.Management.Automation.PSInvalidOperationException] {
            Write-Host '（当前为非交互环境，跳过等待按键）'
        }
    }
}

if ($failure) { exit 1 }
