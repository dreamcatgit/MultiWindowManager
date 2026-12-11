<#
.SYNOPSIS
    Build WinMux and run it.

.DESCRIPTION
    The short path for trying the app. Builds the solution, then launches the shell with an
    optional session file. Use scripts\publish.ps1 when you want a standalone dist\ folder
    instead of running out of the build tree.

.EXAMPLE
    .\scripts\run.ps1
    Build and run with the default session (a cmd pane beside the file browser).

.EXAMPLE
    .\scripts\run.ps1 -Session .\examples\cmd-and-explorer.toml
    Build and run a saved layout.

.EXAMPLE
    .\scripts\run.ps1 -NoBuild -Wait
    Run what is already built and keep the console attached until the window closes.
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    # A session .toml to open. Defaults to WinMux's own default layout.
    [string]$Session,

    # Isolated profile for this checkout. Defaults to artifacts\dev-data.
    [string]$DataDirectory,

    # Run the already-built binaries instead of building first.
    [switch]$NoBuild,

    # Open a session under examples\ directly, accepting that WinMux will write back to it.
    [switch]$InPlace,

    # Block until the window closes, and report its exit code.
    [switch]$Wait,

    # A .NET 10 directory to build and run with. Defaults to DOTNET_ROOT, the host dotnet when it
    # has .NET 10, or a local cache. See WinMux.Dotnet.ps1 for the resolution order.
    [string]$DotnetRoot,

    # Anything after -- is passed through to WinMux.exe unchanged.
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$Passthrough
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$sourceRoot = Join-Path $repo 'src'

# WinMux targets net10.0: the SDK is needed to build and the runtime is needed to launch. A host
# that only has an older SDK (this machine has 9.0.313) fails at build time with a framework error,
# so resolve the directory once and use it for both steps. DOTNET_ROOT must be set for the child
# process too, because WinMux.exe is an apphost that looks there for the runtime.
. (Join-Path $PSScriptRoot 'WinMux.Dotnet.ps1')
$dotnetDirectory = Resolve-WinMuxDotnetRoot -Explicit $DotnetRoot
$dotnetExe = Join-Path $dotnetDirectory 'dotnet.exe'

$shell = Join-Path $sourceRoot "WinMux.Shell\bin\x64\$Configuration\net10.0-windows\WinMux.exe"
if (-not $DataDirectory) { $DataDirectory = Join-Path $repo 'artifacts\dev-data' }
$DataDirectory = [IO.Path]::GetFullPath($DataDirectory)
New-Item -ItemType Directory -Path $DataDirectory -Force | Out-Null

if (-not $NoBuild) {
    & $dotnetExe build (Join-Path $sourceRoot 'WinMux.slnx') -c $Configuration
    if ($LASTEXITCODE -ne 0) { throw "WinMux build failed with exit code $LASTEXITCODE." }
}

if (-not (Test-Path -LiteralPath $shell)) {
    throw "WinMux.exe is not at $shell. Run without -NoBuild, or check the configuration."
}

# A missing PaneHost only shows up much later, as a foreign-app pane that refuses to start.
$paneHost = Join-Path (Split-Path -Parent $shell) 'WinMux.PaneHost.exe'
if (-not (Test-Path -LiteralPath $paneHost)) {
    throw "WinMux.PaneHost.exe is missing beside WinMux.exe. Foreign-app panes cannot start; rebuild without -NoBuild."
}

$arguments = @()
if ($Session) {
    $resolved = (Resolve-Path -LiteralPath $Session).Path

    # A session file is live: WinMux saves the layout back to whatever it opened. That is right for
    # a session and wrong for an example, which is documentation — opening one directly rewrites it
    # and strips its comments. Copy it aside unless the caller insists.
    $examples = Join-Path $repo 'examples'
    if (-not $InPlace -and $resolved.StartsWith($examples, [StringComparison]::OrdinalIgnoreCase)) {
        $scratch = Join-Path $DataDirectory ("example-" + (Split-Path -Leaf $resolved))
        Copy-Item -LiteralPath $resolved -Destination $scratch -Force
        Write-Host "Session: $scratch"
        Write-Host "         (copied from $resolved so the example is not overwritten; -InPlace to edit it)"
        $resolved = $scratch
    }
    else {
        Write-Host "Session: $resolved"
    }

    $arguments += $resolved
}
if ($Passthrough) { $arguments += $Passthrough }

Write-Host "Running:  $shell"
Write-Host ".NET:     $dotnetDirectory"
Write-Host "Data:     $DataDirectory"
$previousDataDirectory = [Environment]::GetEnvironmentVariable('WINMUX_DATA_DIR', 'Process')
$previousDotnetRoot = [Environment]::GetEnvironmentVariable('DOTNET_ROOT', 'Process')
# Start-Process rejects an empty ArgumentList ("Null, empty or contains a null value"), and the
# plain ".\scripts\run.ps1" path has no arguments at all. Splat the parameter only when there is
# something to pass.
$startParameters = @{ FilePath = $shell }
if ($arguments.Count -gt 0) { $startParameters['ArgumentList'] = $arguments }

try {
    [Environment]::SetEnvironmentVariable('WINMUX_DATA_DIR', $DataDirectory, 'Process')
    [Environment]::SetEnvironmentVariable('DOTNET_ROOT', $dotnetDirectory, 'Process')
    if ($Wait) {
        $process = Start-Process @startParameters -PassThru -Wait
        Write-Host "WinMux exited with code $($process.ExitCode)."
        exit $process.ExitCode
    }

    Start-Process @startParameters | Out-Null
}
finally {
    [Environment]::SetEnvironmentVariable('WINMUX_DATA_DIR', $previousDataDirectory, 'Process')
    [Environment]::SetEnvironmentVariable('DOTNET_ROOT', $previousDotnetRoot, 'Process')
}
