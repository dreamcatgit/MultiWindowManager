# WinMux (Community Fork)

[简体中文](README.md) | English

Find the downloads under Assets on the [GitHub Release v0.0.0-alpha.0.4 page](https://github.com/dreamcatgit/MultiWindowManager/releases/tag/v0.0.0-alpha.0.4).

A multi-pane terminal manager for Windows, forked from the WinMux 0.8.3 base (.NET 10 + Avalonia 12).
On top of the original pane, tab, and session-restore features, this repository adds **Simplified Chinese localization** and **script tabs** (drag a `.ps1` / `.psm1` into the window to create a runnable, manageable tab).

## Features

- Panes, tabs, and stack layouts with session save/restore
- Script tabs: drag-and-drop to create tabs, a script library window, a run-argument dialog, run / stop / restart, and run-state badges
- Restored script tabs **do not run automatically**; they wait in a pending state until you press Run
- Simplified Chinese is the default UI language; English can be selected in settings
- The built-in update check is disabled (see "Update channel" below)

## Requirements

| Purpose | Requirement |
| --- | --- |
| Build | .NET 10 SDK |
| Framework-dependent run | .NET 10 Desktop Runtime |
| Self-contained / portable | No .NET installation required |
| Installer | Inno Setup 7 (`build-installer.ps1` needs `ISCC.exe`) |
| Scripts | PowerShell 5.1 or newer |

If the host only has an older SDK, the scripts resolve .NET 10 in this order (see [WinMux.Dotnet.ps1](scripts/WinMux.Dotnet.ps1)):

1. An explicit `-DotnetRoot`;
2. The `DOTNET_ROOT` environment variable (must contain a 10.x runtime);
3. `dotnet` on `PATH` (must ship a 10.x SDK);
4. A local cache directory, `C:\Users\Administrator\.cache\dotnet10` by default (other accounts should pass `-DotnetRoot`).

## Product configuration

Edit root [Product.props](Product.props) to set the display name (`WinMuxDisplayName`), version (`WinMuxProductVersion`), executable and setup icon (`WinMuxIconPath`), and in-app logo (`WinMuxLogoPath`). Leave the version empty to use MinVer and Git tags. Use `$(MSBuildThisFileDirectory)assets/filename` for repository-relative artwork. Executable names, the installer ID, and session storage paths use stable WinMux identifiers.

## Repository layout

```text
run_dev.ps1                     Development entry point (dotnet watch hot reload by default)
Product.props                   Product version, name, and artwork
Directory.Build.props          Shared MSBuild settings for the solution
global.json                    Pinned .NET SDK version
assets/                        Icons and icon generation script
release-github.ps1              Local private release script (git-ignored, never published)
run.cmd / publish.cmd           Double-click wrappers that call scripts\
scripts/                        Build, run, packaging, and acceptance scripts plus fixtures
installer/                      Installer sources (WinMux.iss)
examples/                       Example sessions (cmd-and-explorer.toml, etc.)
website/                        Static site (GitHub Pages sources)
artifacts/                      Generated data: dev-data, portable packages, acceptance data
dist/                           Release output: publish folder, ZIP, setup.exe
src/
  WinMux.slnx                   Solution
  WinMux.Shell/                 Desktop shell (Avalonia)
  WinMux.Core/                  Platform-independent domain logic (no Process / P-Invoke)
  WinMux.Panes/                 Pane runtime and providers
  WinMux.PaneHost/              Foreign-app host (separate process, never SetParent into the shell)
  WinMux.Cli/                   wmux command line
  WinMux.Platform*/             Win32 and platform adapters
  WinMux.Pty/                   ConPTY
  WinMux.Terminal/              Terminal emulation
  *.Tests/                      Layer tests
```

## Quick start

```powershell
# From the project root: development mode, hot reload on C# saves, Ctrl+C to stop
.\run_dev.ps1

# Build and launch once
.\run_dev.ps1 -NoWatch

# Launch existing build output (blocked when the output is older than the sources)
.\run_dev.ps1 -NoBuild

# Isolated data directory, so repeated settings/language tests do not touch real config
.\run_dev.ps1 -DataDirectory .\artifacts\my-data

# Open a specific session through the one-shot entry point (run_dev has no -Session)
.\scripts\run.ps1 -Session .\examples\cmd-and-explorer.toml
```

One-shot launches can also use `scripts/run.ps1` directly:

```powershell
.\scripts\run.ps1                                   # Release build and launch
.\scripts\run.ps1 -NoBuild -Wait                    # Do not build; wait for the window and print the exit code
.\scripts\run.ps1 -Session .\examples\tabs-and-splits.toml
```

## Scripts

Build, run, packaging, and acceptance scripts live in `scripts/`; `run_dev.ps1` and the private release script `release-github.ps1` live in the project root.

| Script | Purpose |
| --- | --- |
| `run_dev.ps1` | Development entry point. Debug uses `dotnet watch` hot reload; data defaults to `<root>\artifacts\dev-data` |
| `run.ps1` | Build and launch. Release by default; resolves .NET 10 and injects it into the child process |
| `publish.ps1` | Produce a versioned publish folder and ZIP (framework-dependent or `-SelfContained`) |
| `package-portable.ps1` | Produce a portable package: bundled runtime, data beside the folder, ZIP + SHA256 + archive read-back check |
| `build-installer.ps1` | Package a publish folder into `setup.exe` with Inno Setup |
| `install-inno-setup.ps1` | Download and verify a pinned Inno Setup (portable install, no registry writes) |
| `test-installer.ps1` | Silently install to a temp folder, verify registration, then uninstall |
| `script-tab-acceptance.ps1` | Guided manual acceptance for script tabs (grouped steps + fixtures) |
| `third-party-notices.ps1` | Collect third-party licenses and notices |
| `verify-mixed-dpi.ps1` | Mixed-DPI scenario verification |
| `phase2-demo.ps1` / `phase3-demo.ps1` / `phase4-demo.ps1` | Staged feature demos |
| `WinMux.Dotnet.ps1` | Dot-sourced .NET 10 resolver; not meant to run on its own |

### Common parameters

```powershell
# run_dev.ps1
-Configuration Debug|Release   Debug by default
-NoBuild                       Skip the build (error if output is older than sources)
-Wait                          Wait for the window and print the exit code
-NoWatch                       Build and launch once (Release / NoBuild / Wait imply one-shot mode)
-NoPause                       Skip the final Enter prompt for automation
-DataDirectory <folder>        Isolated data directory
-DotnetRoot <folder>           Explicit .NET 10 directory

# run.ps1
-Configuration Release|Debug   Release by default
-Session <toml>                Open a specific session
-DataDirectory <folder>        Defaults to <root>\artifacts\dev-data
-NoBuild                       Use existing build output
-InPlace                       Write the session file back under examples
-Wait                          Block until the window closes
-DotnetRoot <folder>           Explicit .NET 10 directory

# publish.ps1
-Configuration Release|Debug
-Destination <folder>          Defaults to dist\WinMux-<version>-win-x64
-SelfContained                 Carry the runtime
-NoArchive                     Folder only, no ZIP
-NoReadyToRun                  Disable ReadyToRun (slower startup)
-Offline                       Offline: ignore unreachable feeds, disable audit and ReadyToRun

# package-portable.ps1
-Configuration Release|Debug
-Destination <folder>          Defaults to artifacts\portable\WinMux-<version>-portable-win-x64
-NoArchive                     Folder only
-Offline                       Offline packaging
```

> Anti-vanishing convention: interactive scripts (`package-portable.ps1`, `release-github.ps1`, `script-tab-acceptance.ps1`, demos) always wait for Enter before exiting; `package-portable.ps1` and `release-github.ps1` accept `-NoPause` to skip it. `run.ps1` / `run_dev.ps1` / `publish.ps1` are automation-friendly and report results through exit codes without an interactive pause.

## One-click release (release-github.ps1)

`release-github.ps1` sits in the project root. It is a local private release orchestrator, listed in `.gitignore`, and is not published.
It chains "commit → read version → package → dual-remote push → tag → GitHub Release upload" into a single run. Uploads use the GitHub REST API and do not require the `gh` CLI.

**Three steps for first-time use** (all variables live in the config block at the top of the script):

1. Change `$ConfigGitHubRepoUrl` to your own repository (HTTPS and SSH are both supported);
2. Set the token environment variable; the script only reads it and never writes it to disk:

   ```powershell
   $env:GITHUB_TOKEN = 'ghp_xxxxxxxx'
   ```

3. Adjust dual-push and packaging switches as needed: `$ConfigPushPrimary`, `$ConfigPrimaryRepoUrl`, `$ConfigBuildPortable`, `$ConfigBuildInstaller`.

| Variable | Default | Purpose |
| --- | --- | --- |
| `$ConfigGitHubRepoUrl` | `https://github.com/dreamcatgit/MultiWindowManager.git` | Your GitHub repository; must be changed |
| `$ConfigGitHubRemoteName` | `github` | GitHub remote name; added when missing and realigned when the URL differs |
| `$ConfigPushPrimary` | `$true` | Also push to the internal primary remote; `$false` pushes GitHub only |
| `$ConfigPrimaryRemoteName` | `origin` | Primary remote name |
| `$ConfigPrimaryRepoUrl` | internal URL | Primary remote URL; an existing URL is never overwritten |
| `$ConfigBranchName` | `master` | Release branch |
| `$ConfigBuildPortable` | `$true` | Build the portable ZIP (self-contained runtime + SHA256) |
| `$ConfigBuildInstaller` | `$true` | Build the installer EXE (Inno Setup) |
| `$ConfigAutoInstallInno` | `$true` | Download the pinned Inno Setup when `ISCC.exe` is missing |
| `$ConfigTagPrefix` | `v` | Tag prefix; tags look like `v0.8.3` |
| `$ConfigPreRelease` | `auto` | Mark as pre-release when the version has a suffix such as `-alpha` |
| `$ConfigCreateGitTag` | `$true` | Create and push the local tag |
| `$ConfigReplaceAssets` | `$true` | Re-runs update an existing release and replace same-named assets |
| `$ConfigTokenEnvNames` | `GITHUB_TOKEN, GH_TOKEN` | Token environment variable lookup order |

Common commands:

```powershell
.\release-github.ps1 -DryRun                 # Preview: changes, version, artifact paths, token readiness
.\release-github.ps1 -CreateRepository -UpdateRepository  # Create or sync repository metadata only
.\release-github.ps1 -UpdateRepository                    # Sync description and topics only
.\release-github.ps1 -Publish                         # Full release
.\release-github.ps1 -Publish -SkipPackages           # Reuse same-version artifacts already in dist / artifacts
.\release-github.ps1 -Publish -SkipUpload             # Commit, package, push, tag; no Release
.\release-github.ps1 -Publish -SkipPush               # Commit, package, upload; no push
.\release-github.ps1 -Publish -GitHubRepoUrl https://github.com/<you>/<repo>.git -Message 'chore: release'
```

To package without uploading, call the public scripts directly and change their parameters:

```powershell
.\scripts\publish.ps1 -SelfContained -Destination .\dist\my-build
.\scripts\package-portable.ps1 -Offline -Destination .\artifacts\portable\my-build
.\scripts\build-installer.ps1 -SourceDirectory .\dist\WinMux-<version>-win-x64 -Iscc <ISCC.exe>
```

Before committing, a release run automatically syncs the config variable tables in the README and both guides (default column only; descriptions stay hand-written). Sync alone or skip it:

```powershell
.\release-github.ps1 -UpdateDocs      # Sync docs only; no commit, packaging, or push
.\release-github.ps1 -Publish -NoDocsUpdate    # Skip the sync for this release run
```

For the full variable reference, parameter overrides, packaging recipes, and troubleshooting see:
[English guide](docs/release-script-guide.md) · [中文说明](docs/发布脚本配置与打包说明.md)

## Packaging

### 1. Publish folder (dist)

```powershell
.\scripts\publish.ps1                    # Framework-dependent
.\scripts\publish.ps1 -SelfContained     # Carry the runtime
```

Output: `dist\WinMux-<version>-win-x64\` and a matching `.zip`. The folder is **flat**: `WinMux.PaneHost.exe` must sit next to `WinMux.exe`, because the shell looks for it there. The framework-dependent build needs the .NET 10 Desktop Runtime on the target machine.

### 2. Portable (no-install) package

```powershell
.\scripts\package-portable.ps1              # Online
.\scripts\package-portable.ps1 -Offline     # Offline machine
.\scripts\package-portable.ps1 -NoArchive   # Folder only
```

Output under `artifacts\portable\`: the portable folder, a ZIP, and `.zip.sha256.txt`. The script guarantees three things:

- **Bundled runtime**: self-contained publish, verified by checking that `coreclr.dll` / `hostfxr.dll` / `hostpolicy.dll` exist;
- **No data leakage**: `WinMux-Portable.cmd` sets `WINMUX_DATA_DIR=%~dp0data` before launching, so settings, sessions, and the script library move with the folder; the isolated data directory also makes WinMux skip registry writes;
- **Verifiable**: a SHA256 is generated, and the archive is read back to confirm the launcher and main executable are inside.

Packaging reuses `publish.ps1`; the portable script only adds the portable-specific parts. If a freshly published file is briefly locked (common with antivirus scanning), compression retries automatically.

### 3. Installer (setup.exe)

```powershell
.\scripts\publish.ps1
.\scripts\build-installer.ps1 -Iscc (.\scripts\install-inno-setup.ps1 -Destination $env:TEMP\inno)
.\scripts\test-installer.ps1 -Setup .\dist\WinMux-<version>-win-x64-setup.exe
```

- Output: `dist\WinMux-<version>-win-x64-setup.exe`
- Installer source: `installer\WinMux.iss`
- Installs **per user**, no administrator rights; uninstalling removes the whole install folder
- `test-installer.ps1` silently installs to a temp folder, checks the uninstall registry entry and version, then uninstalls; it exits early when the same AppId is already installed, to avoid breaking an existing installation

### Update channel

This build **disables the built-in update check**: `Enabled = false` in `src/WinMux.Shell/Update/UpdateService.cs`, so the startup check, the Help > Check for updates item, the About update section, and the update group in Settings no longer touch the network.

The release constants still point at the upstream project `rennerdo30/winmux`; an enabled check would treat upstream releases as updates and overwrite this fork. To use your own channel:

1. Publish a release in your own repository (asset names and checksums must follow the existing `GitHubReleases` / `UpdateInstaller` conventions);
2. Change `Links.Owner` and `Links.Repository` in `UpdateService.cs`;
3. Set `Enabled` back to `true`.

## Data directory and configuration

- Default data directory: `%APPDATA%\WinMux`
- Override with the `WINMUX_DATA_DIR` environment variable
  - Development: `<root>\artifacts\dev-data` (the `run_dev.ps1` default)
  - Portable: `<portable folder>\data`
- Main files: `settings.toml` (appearance, language, update switches), `session.toml` (layout and session), `scripts.toml` (script library)
- Restored script tabs stay pending and **do not run automatically**

## Language

The UI defaults to Simplified Chinese (`zh-hans`). Settings > Language offers "简体中文 / English"; newly opened windows use the new language immediately, while the whole UI needs a WinMux restart.

## Script tabs

- Drag a `.ps1` / `.psm1` anywhere onto the window to create a tab (it joins the stack of the pane it lands on)
- `.psm1` loads via `Import-Module '<path>'`; functions stay in the `-NoExit` session, and modules **do not** forward run arguments
- Drags that start inside the file browser keep the original copy/move semantics and do not create tabs
- Dropping onto a pane that hosts a foreign app does nothing: a separate `WinMux.PaneHost` native window covers that area, so the event never reaches the shell (architectural limitation)
- Command line: `wmux script list` shows the script library, `wmux script import <path...>` supports multiple files with a failure summary, `wmux script run|stop|restart` targets the active window

Acceptance script:

```powershell
.\scripts\script-tab-acceptance.ps1 -NoBuild -Configuration Release
```

## Testing

```powershell
$env:DOTNET_ROOT = 'C:\Users\Administrator\.cache\dotnet10'
$env:AVALONIA_TELEMETRY_OPTOUT = '1'
dotnet test .\src\WinMux.slnx -c Release -p:NuGetAudit=false
```

Known baseline failures: two cases in `WinMux.Shell.Tests.PinnedTabTests` (Headless click hit-testing), unrelated to feature changes.

## FAQ

**Build fails with `MSB4018`, or new tests "disappear" and the total does not grow**

Avalonia's `AvaloniaStatsTask` tries to write telemetry logs; in sandboxes or with restricted permissions that fails, aborts the build, and leaves stale assemblies behind. Set:

```powershell
$env:AVALONIA_TELEMETRY_OPTOUT = '1'
```

**It asks for .NET 10 but the system only has .NET 9**

Launch through the scripts in the project root or `scripts/`; they resolve and inject .NET 10. For a custom install location pass `-DotnetRoot`. The last-resort fallback in `WinMux.Dotnet.ps1` is `C:\Users\Administrator\.cache\dotnet10`, so other accounts must specify one explicitly.

**The UI looks unchanged after `-NoBuild`**

`run_dev.ps1` detects "output older than sources" and fails; `run.ps1` does not perform that check, so drop `-NoBuild` after changes.

**The version is always `0.0.0-alpha.0`**

The repository has no `v*` tags, so MinVer has nothing to derive a version from and falls back to its default. Tag a commit (for example `v0.9.0`) and the publish folder, ZIP, and installer names all become correct.

**Offline packaging fails with `NU1301`**

Add `-Offline`: ignore unreachable feeds, disable the vulnerability audit, and disable ReadyToRun (which needs to download crossgen2).

**Dragging a script does nothing**

1. Make sure the drop target is not a pane hosting a foreign app (a separate native window covers it);
2. If UAC is enabled and WinMux runs elevated, Windows silently rejects files dragged from Explorer; run WinMux as a normal user;
3. Dragging inside the file browser means move/copy and does not create a tab.

## License

This project is derived from the MIT-licensed WinMux base. Packages include `THIRD-PARTY-NOTICES.txt`; third-party licenses and notices are collected by `scripts/third-party-notices.ps1`.
