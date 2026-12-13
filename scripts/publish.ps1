<#
.SYNOPSIS
    Package WinMux into a versioned release folder and zip under dist\.

.DESCRIPTION
    Produces dist\WinMux-<version>-win-x64\ and the matching .zip: WinMux.exe, the wmux CLI,
    WinMux.PaneHost.exe, the shipped foreign-app quirks database, the example sessions, LICENSE and
    a short README. The folder is deliberately flat — PaneHost has to sit beside WinMux.exe,
    because that is where the shell looks for it.

    Framework-dependent by default, so it needs the .NET 10 desktop runtime. -SelfContained
    produces a copy that carries its own runtime and needs nothing installed.

.EXAMPLE
    .\scripts\publish.ps1
    Package the current version into dist\.

.EXAMPLE
    .\scripts\publish.ps1 -SelfContained
    Package a copy that runs on a machine with no .NET.
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    # Where to put the release folder. Defaults to dist\WinMux-<version>-win-x64.
    [string]$Destination,

    # Carry the .NET runtime along, for a machine that has none.
    [switch]$SelfContained,

    # Skip the .zip and leave only the folder.
    [switch]$NoArchive,

    # Skip ReadyToRun (slower startup). Needed when the crossgen2 runtime pack is not already cached,
    # for example on a machine that cannot reach nuget.org.
    [switch]$NoReadyToRun,

    # Build without contacting nuget.org: ignore unreachable sources and turn off the vulnerability
    # audit, which is the one restore step that must reach the network even when every package is
    # cached locally. Implies -NoReadyToRun, because the crossgen2 pack is normally downloaded.
    [switch]$Offline
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$sourceRoot = Join-Path $repo 'src'
$shellProject = Join-Path $sourceRoot 'WinMux.Shell\WinMux.Shell.csproj'

# WinMux targets net10.0, and this script calls `dotnet` by name several times (msbuild, publish,
# and the notices script it invokes). A host with only an older SDK fails every one of them, so
# resolve the .NET 10 directory once and put it first on PATH; that fixes the bare calls too.
. (Join-Path $PSScriptRoot 'WinMux.Dotnet.ps1')
$dotnetDirectory = Resolve-WinMuxDotnetRoot
$dotnetExe = Join-Path $dotnetDirectory 'dotnet.exe'
$env:DOTNET_ROOT = $dotnetDirectory
$env:PATH = "$dotnetDirectory;$env:PATH"

# One source of truth: the git tag, through MinVer. Reading it back from MSBuild rather than
# working it out here means the folder name can never disagree with what the binaries report about
# themselves.
#
# `-t:MinVer` matters. Without it MSBuild reports the property as it was *evaluated*, before any
# target has run, and MinVer sets the version from a target -- so the answer would be the 1.0.0
# MSBuild invents when nobody has said otherwise, and every package would be named for a version
# that does not exist.
# A single -getProperty prints the bare value, so the last non-empty line is it. (Ask for two and
# MSBuild prints a JSON object instead, which is a trap worth knowing about rather than hitting.)
# MinVer warnings are interleaved with msbuild's stdout; accept only a real version line, or the
# warning ends up in folder and archive names. Relax ErrorActionPreference while reading it: when a
# caller redirects stderr, a native warning becomes a terminating error under 'Stop'.
$previousErrorAction = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
try {
    $versionOutput = & $dotnetExe msbuild $shellProject -t:MinVer -getProperty:Version `
        -p:Platform=x64 -nologo 2>&1
}
finally {
    $ErrorActionPreference = $previousErrorAction
}
$version = $versionOutput | Where-Object { "$_" -match '^\s*\d+\.\d+\.\d+([\w.+-]*)\s*$' } | Select-Object -Last 1
if ($version) { $version = "$version".Trim() } else { $version = '' }
if (-not $version) { throw 'Could not read the product version from MSBuild.' }
if ($LASTEXITCODE -ne 0 -or -not $version) { throw 'Could not read the product version from MSBuild.' }

$name = "WinMux-$version-win-x64"
if ($SelfContained) { $name += '-selfcontained' }
if (-not $Destination) { $Destination = Join-Path $repo "dist\$name" }

if (Test-Path -LiteralPath $Destination) { Remove-Item -LiteralPath $Destination -Recurse -Force }
New-Item -ItemType Directory -Path $Destination -Force | Out-Null
$Destination = (Resolve-Path -LiteralPath $Destination).Path

$common = @(
    '-c', $Configuration,
    '-r', 'win-x64',
    '--self-contained', $(if ($SelfContained) { 'true' } else { 'false' }),
    '-o', $Destination
)
# These go to the implicit restore that publish performs.
if ($Offline) { $common += @('--ignore-failed-sources', '-p:NuGetAudit=false') }
$readyToRun = if ($NoReadyToRun -or $Offline) {
    '-p:PublishReadyToRun=false'
}
else {
    '-p:PublishReadyToRun=true'
}

Write-Host "Packaging WinMux $version ($Configuration, win-x64)..." -ForegroundColor Cyan

# Publishing for a RID makes NuGet add an empty "net10.0/win-x64" section to every
# packages.lock.json. The sections are harmless in themselves, but CI restores *without* a RID and
# --locked-mode then fails NU1004 across the whole solution -- which is exactly how preparing 0.7.0
# broke the build, because the rewritten files looked like part of the change and got committed.
#
# Setting RestorePackagesWithLockFile=false is refused outright (NU1005) while lock files exist, so
# the fix is blunter and more obviously correct: remember them, and put them back afterwards.
# Packaging does not get to decide what the lock files say.
$lockFiles = Get-ChildItem -LiteralPath $sourceRoot -Recurse -Filter 'packages.lock.json' |
    Where-Object { $_.FullName -notmatch '[\\/](obj|bin)[\\/]' }
$lockContents = @{}
foreach ($lockFile in $lockFiles) {
    $lockContents[$lockFile.FullName] = [System.IO.File]::ReadAllBytes($lockFile.FullName)
}

try {
    # Compile the UI's startup path ahead of time. This is a local build step; no package is
    # released or uploaded by dotnet publish.
    & $dotnetExe publish $shellProject @common $readyToRun
    if ($LASTEXITCODE -ne 0) { throw "Publishing WinMux.Shell failed with exit code $LASTEXITCODE." }

    # Shell's project reference copies the normal PaneHost build. Publish PaneHost into the same
    # folder afterwards so its own executable and DLL are ReadyToRun too.
    & $dotnetExe publish (Join-Path $sourceRoot 'WinMux.PaneHost\WinMux.PaneHost.csproj') @common $readyToRun
    if ($LASTEXITCODE -ne 0) { throw "Publishing WinMux.PaneHost failed with exit code $LASTEXITCODE." }

    & $dotnetExe publish (Join-Path $sourceRoot 'WinMux.Cli\WinMux.Cli.csproj') @common
    if ($LASTEXITCODE -ne 0) { throw "Publishing WinMux.Cli failed with exit code $LASTEXITCODE." }
}
finally {
    foreach ($path in $lockContents.Keys) {
        if ((Get-FileHash -LiteralPath $path).Hash -ne
            (Get-FileHash -InputStream ([System.IO.MemoryStream]::new($lockContents[$path]))).Hash) {
            [System.IO.File]::WriteAllBytes($path, $lockContents[$path])
        }
    }
}

# Things a person unzipping this will want and cannot rebuild.
Copy-Item -LiteralPath (Join-Path $sourceRoot 'LICENSE') -Destination $Destination

# The licences of everything we ship beside our own code. MIT, BSD and Apache all require the
# notice to travel with the binaries, and about forty third-party DLLs are in this folder.
& (Join-Path $PSScriptRoot 'third-party-notices.ps1') -Destination $Destination
$examples = Join-Path $Destination 'examples'
New-Item -ItemType Directory -Path $examples -Force | Out-Null
Copy-Item -Path (Join-Path $repo 'examples\*.toml') -Destination $examples

@"
WinMux $version (win-x64)
=========================

A window multiplexer for Windows: tmux's layout model applied to whole applications.

Run it
------
  WinMux.exe                       the default layout
  WinMux.exe examples\tabs-and-splits.toml    a layout with nested tab groups

Launch WinMux.exe once from this folder to register it for your Windows account. After that,
type winmux in Explorer's address bar or the Run dialog. Moving the folder? Launch WinMux.exe
from its new location once to update the registration. No administrator access or PATH change
is needed. For cmd/PowerShell commands, use wmux.exe from this folder.

Note that a session file is LIVE: WinMux saves your layout back to the file you opened, so
copy an example before editing it if you want to keep the original.

$(if ($SelfContained) { "This copy carries its own .NET runtime; nothing needs to be installed." } else { "Requires the .NET 10 desktop runtime: https://dotnet.microsoft.com/download" })

Everything is on the toolbar. The keyboard is tmux-style: Ctrl+Shift+P then % or " to split,
arrows to move focus, c for a tab, v for a tab group with tabs down the side, x to close,
: for the command palette.

foreign-app-quirks.json beside this file is yours to edit; it maps applications to an
embedding strategy and a window-selection rule.

Source and issues: https://github.com/dreamcatgit/MultiWindowManager
MIT licensed; see LICENSE. The components shipped alongside it are listed in
THIRD-PARTY-NOTICES.txt.

The command line is wmux.exe in this folder: wmux help lists what it can do.
"@ | Set-Content -LiteralPath (Join-Path $Destination 'README.txt') -Encoding utf8

# Verify rather than trust. Each of these is invisible until it is needed at runtime.
$required = @(
    @{ Path = 'WinMux.exe';              Why = 'the shell itself' },
    @{ Path = 'WinMux.PaneHost.exe';     Why = 'foreign-app panes cannot start without it' },
    @{ Path = 'wmux.exe';                Why = 'the command line surface' },
    @{ Path = 'foreign-app-quirks.json'; Why = 'foreign-app selection rules' },
    @{ Path = 'LICENSE';                 Why = 'the licence this ships under' },
    @{ Path = 'THIRD-PARTY-NOTICES.txt'; Why = 'the licences of everything shipped beside us' },
    @{ Path = 'README.txt';              Why = 'how to run it' }
)
$missing = $required | Where-Object { -not (Test-Path -LiteralPath (Join-Path $Destination $_.Path)) }
if ($missing) {
    $detail = ($missing | ForEach-Object { "$($_.Path) ($($_.Why))" }) -join '; '
    throw "Packaging produced an incomplete release: missing $detail"
}

# Existence is not enough, and this is not hypothetical. The CLI used to be called winmux.exe,
# which on a case-insensitive filesystem IS WinMux.exe: it published second, overwrote the shell,
# and every package shipped the console CLI under the name the README tells people to run. The
# check above passed the whole time, because both entries resolved to the one surviving file.
#
# So check what the file *is*. A Windows PE header records its subsystem: 2 = GUI, 3 = console.
function Get-PESubsystem {
    param([string] $Path)
    $bytes = [System.IO.File]::ReadAllBytes($Path)
    $peHeader = [BitConverter]::ToInt32($bytes, 0x3C)
    return [BitConverter]::ToUInt16($bytes, $peHeader + 0x5C)
}

$shellExe = Join-Path $Destination 'WinMux.exe'
$cliExe = Join-Path $Destination 'wmux.exe'

$shellSubsystem = Get-PESubsystem $shellExe
if ($shellSubsystem -ne 2) {
    throw "WinMux.exe is not a GUI application (subsystem $shellSubsystem, expected 2). Something overwrote the shell."
}

$cliSubsystem = Get-PESubsystem $cliExe
if ($cliSubsystem -ne 3) {
    throw "wmux.exe is not a console application (subsystem $cliSubsystem, expected 3)."
}

# And that they really are two files, not one name seen twice.
if ((Get-Item $shellExe).Length -eq (Get-Item $cliExe).Length -and
    (Get-FileHash $shellExe).Hash -eq (Get-FileHash $cliExe).Hash) {
    throw "WinMux.exe and wmux.exe are the same file. The shell and the CLI have collided again."
}

$size = (Get-ChildItem -LiteralPath $Destination -Recurse -File | Measure-Object -Property Length -Sum).Sum
Write-Host ''
Write-Host "Release folder: $Destination  ($([math]::Round($size / 1MB, 1)) MB)" -ForegroundColor Green

if (-not $NoArchive) {
    $archive = Join-Path (Split-Path -Parent $Destination) "$name.zip"
    if (Test-Path -LiteralPath $archive) { Remove-Item -LiteralPath $archive -Force }
    Compress-Archive -Path (Join-Path $Destination '*') -DestinationPath $archive -CompressionLevel Optimal
    $zipSize = (Get-Item -LiteralPath $archive).Length
    Write-Host "Archive:        $archive  ($([math]::Round($zipSize / 1MB, 1)) MB)" -ForegroundColor Green
}

Write-Host ''
Write-Host "Run it with:    $(Join-Path $Destination 'WinMux.exe')"
