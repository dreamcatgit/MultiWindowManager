<#
.SYNOPSIS
    解析可用于构建并运行 WinMux 的 .NET 10 目录.

.DESCRIPTION
    WinMux 的目标框架是 net10.0, 因此构建需要 .NET 10 SDK, 运行需要
    Microsoft.NETCore.App 10.x 运行时. 本机宿主 dotnet 可能只有旧版,
    所以按下列顺序解析, 供 run.ps1 与验收脚本共用:

      1. 显式传入的 -Explicit 目录;
      2. 环境变量 DOTNET_ROOT, 前提是其中确有 10.x 运行时;
      3. PATH 上的 dotnet, 前提是它带 10.x SDK;
      4. 本地缓存目录 (默认 C:\Users\Administrator\.cache\dotnet10).

    只做探测与返回路径, 不修改全局环境, 便于调用方自行决定生命周期.

.PARAMETER Explicit
    调用方显式指定的目录, 优先级最高.

.PARAMETER LocalCache
    最后回退的本地目录, 便于在只装了旧版 SDK 的机器上离线使用.

.OUTPUTS
    System.String. 含 dotnet.exe 的目录绝对路径.

.EXAMPLE
    . .\WinMux.Dotnet.ps1; $root = Resolve-WinMuxDotnetRoot
#>
function Resolve-WinMuxDotnetRoot {
    [CmdletBinding()]
    param(
        [string]$Explicit,
        [string]$LocalCache = 'C:\Users\Administrator\.cache\dotnet10'
    )

    if ($Explicit) {
        $explicitExe = Join-Path $Explicit 'dotnet.exe'
        if (-not (Test-Path -LiteralPath $explicitExe)) {
            throw "指定的 DotnetRoot 下找不到 dotnet.exe: $explicitExe"
        }
        return $Explicit
    }

    if ($env:DOTNET_ROOT) {
        $envExe = Join-Path $env:DOTNET_ROOT 'dotnet.exe'
        if (Test-Path -LiteralPath $envExe) {
            $envRuntimes = & $envExe --list-runtimes 2>$null
            if ($envRuntimes | Select-String -Pattern 'Microsoft\.NETCore\.App 10\.') {
                return $env:DOTNET_ROOT
            }
        }
    }

    $hostCommand = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($hostCommand) {
        $hostSdks = & $hostCommand.Source --list-sdks 2>$null
        if ($hostSdks | Select-String -Pattern '^10\.') {
            return (Split-Path -Parent $hostCommand.Source)
        }
    }

    if (Test-Path -LiteralPath (Join-Path $LocalCache 'dotnet.exe')) {
        Write-Host "宿主缺少 .NET 10 SDK, 改用本地目录: $LocalCache" -ForegroundColor Yellow
        return $LocalCache
    }

    throw '未找到 .NET 10. 请安装 .NET 10 SDK, 或设置 DOTNET_ROOT, 或用 -DotnetRoot 指定目录.'
}
