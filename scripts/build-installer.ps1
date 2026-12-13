<#
.SYNOPSIS
    Build the WinMux setup program from a folder publish.ps1 produced.

.DESCRIPTION
    Produces dist\WinMux-<version>-win-x64-setup.exe from dist\WinMux-<version>-win-x64\ using
    installer\WinMux.iss. The zip stays the release's update package; the setup program is how a
    person installs WinMux the first time (ADR 0030).

    Needs Inno Setup 7's ISCC.exe: pass -Iscc, put it on PATH, or let scripts\install-inno-setup.ps1
    fetch the pinned version.

.EXAMPLE
    .\scripts\publish.ps1
    .\scripts\build-installer.ps1 -Iscc (.\scripts\install-inno-setup.ps1 -Destination $env:TEMP\inno)
#>
[CmdletBinding()]
param(
    # 发布目录，默认 dist\WinMux-<版本>-win-x64。
    [string]$SourceDirectory,

    # ISCC.exe 路径，默认从 PATH 查找。
    [string]$Iscc,

    # 自动化调用时跳过退出前的回车等待。
    [switch]$NoPause
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$sourceRoot = Join-Path $repo 'src'
$shellProject = Join-Path $sourceRoot 'WinMux.Shell\WinMux.Shell.csproj'

$exitCode = 0
try {
    . (Join-Path $PSScriptRoot 'WinMux.Dotnet.ps1')
    $dotnet = Join-Path (Resolve-WinMuxDotnetRoot) 'dotnet.exe'
    # 执行 MinVer 目标后读取最终版本，固定版本由根目录产品配置提供。
    $version = (& $dotnet msbuild $shellProject -t:MinVer -getProperty:Version -p:Platform=x64 -nologo |
        Where-Object { $_ -match '^\s*\d+\.\d+\.\d+([\w.+-]*)\s*$' } |
        Select-Object -Last 1)
    $exitCode = $LASTEXITCODE
    if ($exitCode -ne 0 -or -not $version) { throw '无法从 MSBuild 读取产品版本。' }
    $version = $version.Trim()

    $properties = 'Product,WinMuxIconPath,WinMuxPublisher,RepositoryUrl,WinMuxIssuesUrl,WinMuxReleasesUrl,Copyright'
    $productJson = & $dotnet msbuild $shellProject "-getProperty:$properties" -p:Platform=x64 -nologo
    $exitCode = $LASTEXITCODE
    if ($exitCode -ne 0) { throw '无法读取产品名称和安装图标。' }
    $product = ($productJson -join "`n" | ConvertFrom-Json).Properties

    # Windows 文件版本使用四段数字，例如 0.7.8-test.8 对应 0.7.8.0。
    $numeric = ($version -split '[-+]')[0]
    if ($numeric -notmatch '^\d+\.\d+\.\d+$') { throw "The product version '$version' is not major.minor.patch[-suffix]." }
    $numeric += '.0'

    if (-not $SourceDirectory) { $SourceDirectory = Join-Path $repo "dist\WinMux-$version-win-x64" }
    if (-not (Test-Path -LiteralPath (Join-Path $SourceDirectory 'WinMux.exe'))) {
        throw "No WinMux.exe in $SourceDirectory. Run scripts\publish.ps1 first."
    }
    $SourceDirectory = (Resolve-Path -LiteralPath $SourceDirectory).Path

    if (-not $Iscc) {
        $found = Get-Command ISCC.exe -ErrorAction SilentlyContinue
        if ($found) { $Iscc = $found.Source }
        if (-not $Iscc) { throw 'ISCC.exe was not found. Pass -Iscc, or run scripts\install-inno-setup.ps1.' }
    }

    $output = Join-Path $repo 'dist'
    $script = Join-Path $repo 'installer\WinMux.iss'

    Write-Host "Building the WinMux $version setup program..." -ForegroundColor Cyan
    $defines = @(
        "/DAppVersion=$version"
        "/DNumericVersion=$numeric"
        "/DProductName=$($product.Product)"
        "/DProductIcon=$($product.WinMuxIconPath)"
        "/DProductPublisher=$($product.WinMuxPublisher)"
        "/DProductRepository=$($product.RepositoryUrl)"
        "/DProductIssues=$($product.WinMuxIssuesUrl)"
        "/DProductReleases=$($product.WinMuxReleasesUrl)"
        "/DProductCopyright=$($product.Copyright)"
        "/DSourceDir=$SourceDirectory"
        "/DOutputDir=$output"
    )
    & $Iscc @defines '/Q' $script
    $exitCode = $LASTEXITCODE
    if ($exitCode -ne 0) { throw "ISCC failed with exit code $exitCode." }

    $setup = Join-Path $output "WinMux-$version-win-x64-setup.exe"
    if (-not (Test-Path -LiteralPath $setup)) { throw "ISCC reported success but $setup does not exist." }

    Write-Host "Setup program:  $setup  ($([math]::Round((Get-Item -LiteralPath $setup).Length / 1MB, 1)) MB)" -ForegroundColor Green
    Write-Output $setup
}
catch {
    if ($exitCode -eq 0) { $exitCode = 1 }
    Write-Host "安装包构建失败：$($_.Exception.Message)" -ForegroundColor Red
}
finally {
    if (-not $NoPause) {
        try { Read-Host '按回车退出' | Out-Null }
        catch [System.Management.Automation.PSInvalidOperationException] { }
    }
}
exit $exitCode
