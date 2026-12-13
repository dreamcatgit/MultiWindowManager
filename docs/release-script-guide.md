# Release Script Configuration and Packaging Guide

This guide is for anyone picking up this repository for the first time. It covers two things:

1. How to configure `release-github.ps1` in the project root (commit, dual-remote push, tag, GitHub Release upload);
2. How to build packages by changing parameters only (`publish.ps1`, `package-portable.ps1`, `build-installer.ps1`).

Chinese version: [发布脚本配置与打包说明.md](发布脚本配置与打包说明.md)

## 1. Scope and prerequisites

| Purpose | Requirement |
| --- | --- |
| Run scripts | PowerShell 5.1 or newer (repository scripts are 5.1-compatible and saved as UTF-8 BOM) |
| Read version / build | .NET 10 SDK (resolved by `scripts/WinMux.Dotnet.ps1`, with a local cache fallback) |
| Push to GitHub | Git and a token with write access to the target repository |
| Build the installer | Inno Setup 7; the script can download a pinned version, or set `$ConfigIsccPath` |
| Upload a release | A GitHub token in an environment variable; uploads use the REST API and do not need `gh` |

`release-github.ps1` lives in the project root and is listed in `.gitignore`. It is a local, private script and is not published; the public repository keeps the generic packaging scripts under `scripts/`.

The script always waits for Enter before exiting, so a double-click or an accidental run leaves the log readable. Pass `-NoPause` for automation.

## 2. What one release run does

Steps run in this order. The first failure stops the run; nothing later is attempted.

1. **Preflight**: git, .NET 10, token (unless upload is skipped), GitHub repository URL, and required packaging scripts.
2. **Sync docs**: write the current config variable names and defaults back into the README and guide variable tables, default column only (`-NoDocsUpdate` disables it).
3. **Commit**: `git add --all`, then create a commit. No changes means the step is skipped, not aborted.
4. **Version**: read the version with MinVer after the commit, so the version reflects the new commit.
5. **Package**: build the portable ZIP first, then the installer EXE (either can be disabled in the config block).
6. **Push**: push to the primary remote (optional), then to GitHub.
7. **Tag**: create and push an annotated tag `v<version>`; an existing remote tag is checked against HEAD first.
8. **Release**: create or update the GitHub Release, upload assets and `.sha256.txt` files, then read the upload responses back to confirm every asset is present.

Behavioral notes:

- The token is read from environment variables only. It is never written to the script or to git config. An HTTPS push that fails is retried with a token URL, and the token is not stored in the remote.
- Every packaging script runs in a separate PowerShell process, so a child script calling `exit` cannot terminate the release script.
- The version comes from `WinMuxProductVersion` in root [Product.props](../Product.props). When empty, MinVer derives it from Git tags.

## 3. First-time configuration

### 3.1 Required changes

Open `release-github.ps1` in the project root and edit the config block:

| Variable | Default | Change to |
| --- | --- | --- |
| `$ConfigGitHubRepoUrl` | `https://github.com/dreamcatgit/MultiWindowManager.git` | Your own GitHub repository; HTTPS is recommended so token push works |
| `$ConfigPrimaryRepoUrl` | Internal Git URL | If you have no internal remote, set `$ConfigPushPrimary` to `$false` |

If `$ConfigGitHubRepoUrl` is still the placeholder, the script fails during preflight and nothing is committed.

### 3.2 Token

The token only needs repository content access:

- Classic token: enable `repo`;
- Fine-grained token: `Contents: Read and write` on the target repository.

Set it in the current PowerShell session (never commit it, never paste it into the script):

```powershell
$env:GITHUB_TOKEN = 'ghp_xxxxxxxx'
```

The script checks the current PowerShell process first, then the current Windows user's environment variables. Within each scope it checks the names in `$ConfigTokenEnvNames`, which defaults to `GITHUB_TOKEN` then `GH_TOKEN`. An already-open terminal can use a token saved in the Windows user scope.

Edit [GitHub.Release.psd1](../GitHub.Release.psd1) to set the repository description, topics, and default visibility. `-CreateRepository` creates a missing personal repository, public by default. `-UpdateRepository` syncs the description and the complete topics list. Add `-UpdateVisibility` to change an existing repository's visibility. Running with no operation switches previews the plan. Packaging and release upload require `-Publish`.

### 3.3 Optional settings

- Commit identity: `$ConfigGitUserName` / `$ConfigGitUserEmail`, written locally only when the repository has none;
- Branch: `$ConfigBranchName`, default `master`;
- Packages: `$ConfigBuildPortable`, `$ConfigBuildInstaller`; disabling both is an error;
- Release behavior: `$ConfigDraft`, `$ConfigPreRelease`, `$ConfigCreateGitTag`, `$ConfigReplaceAssets`.

## 4. Variable reference

### 4.1 Repository and remotes

| Variable | Default | Description |
| --- | --- | --- |
| `$ConfigGitHubRepoUrl` | `https://github.com/dreamcatgit/MultiWindowManager.git` | GitHub repository URL; required; accepts `https://` and `git@github.com:` |
| `$ConfigGitHubRemoteName` | `github` | GitHub remote name; added when missing, realigned when the URL differs |
| `$ConfigPushPrimary` | `$true` | Also push to the primary remote; `$false` pushes GitHub only |
| `$ConfigPrimaryRemoteName` | `origin` | Primary remote name |
| `$ConfigPrimaryRepoUrl` | Internal URL | Primary remote URL; an existing URL is only warned about, never overwritten |
| `$ConfigBranchName` | `master` | Release branch; created when missing |
| `$ConfigCommitTitle` | `chore: 自动提交` | Commit prefix used when `-Message` is omitted, followed by the current time |
| `$ConfigGitUserName` | `root` | Written when the repository has no `user.name` |
| `$ConfigGitUserEmail` | `root@localhost` | Written when the repository has no `user.email` |
| `$ConfigProjectDir` | Script directory | Project root |
| `$ConfigShellProject` | `src\WinMux.Shell\WinMux.Shell.csproj` | Project used to read the MinVer version |

### 4.2 Packaging and artifacts

| Variable | Default | Description |
| --- | --- | --- |
| `$ConfigBuildPortable` | `$true` | Runs `package-portable.ps1` to build the self-contained portable package |
| `$ConfigBuildInstaller` | `$true` | Runs `publish.ps1` (framework-dependent), then `build-installer.ps1` |
| `$ConfigAutoInstallInno` | `$true` | Downloads and verifies the pinned Inno Setup when `ISCC.exe` is missing |
| `$ConfigInnoDirectory` | `artifacts\tools\inno` | Where the downloaded Inno Setup lives |
| `$ConfigIsccPath` | Empty | Explicit `ISCC.exe`; empty means PATH, then the cache directory |
| `$ConfigPublishScript` | `scripts\publish.ps1` | Publish script path |
| `$ConfigPortableScript` | `scripts\package-portable.ps1` | Portable packaging script path |
| `$ConfigInstallerScript` | `scripts\build-installer.ps1` | Installer build script path |
| `$ConfigInnoInstallScript` | `scripts\install-inno-setup.ps1` | Inno Setup download script path |
| `$ConfigDistDirectory` | `dist` | Publish folder and installer output |
| `$ConfigPortableDirectory` | `artifacts\portable` | Portable package output |

### 4.3 Release

| Variable | Default | Description |
| --- | --- | --- |
| `$ConfigTagPrefix` | `v` | Tag prefix; the final tag is `v<version>` |
| `$ConfigReleaseNameTemplate` | `WinMux {0}` | Release title template; `{0}` is the version |
| `$ConfigReleaseNotes` | Empty | Empty means auto-generated: download list, SHA256, last 20 commits |
| `$ConfigDraft` | `$false` | Create the release as a draft |
| `$ConfigPreRelease` | `auto` | `auto` detects a pre-release suffix; `true` / `false` forces it |
| `$ConfigCreateGitTag` | `$true` | Create and push the local tag; when off, GitHub tags the release |
| `$ConfigReplaceAssets` | `$true` | Update an existing release and replace same-named assets |
| `$ConfigUploadChecksumFile` | `$true` | Generate and upload `<artifact>.sha256.txt` |

### 4.4 Authentication and API

| Variable | Default | Description |
| --- | --- | --- |
| `$ConfigTokenEnvNames` | `GITHUB_TOKEN, GH_TOKEN` | Environment variable lookup order; read-only |
| `$ConfigGitHubApiRoot` | `https://api.github.com` | REST API root |
| `$ConfigUserAgent` | `WinMux-Release-Script` | Request header identity; GitHub requires a non-empty value |

### 4.5 Documentation sync

Two config variables drive the automatic sync. They are not listed in the tables above and need no manual value maintenance:

- `$ConfigDocsTargets`: sync targets and language, written as `language:relative-path`; defaults to `README.md`, `README.en.md`, and both guides;
- `$ConfigDocsRedactedVariables`: variables excluded from the sync, `$ConfigPrimaryRepoUrl` by default, so an internal address never reaches public documentation.

The sync only matches table rows whose first column is a single `$ConfigXxx` and replaces the second column (the default). Description columns, rows combining several variables, and variables that do not exist in the script are left untouched.

## 5. Command-line parameters

Parameters override the config block for the common cases; everything else must be edited in the script header.

| Parameter | Effect |
| --- | --- |
| `-Message <text>` | Commit message; defaults to `$ConfigCommitTitle` plus a timestamp |
| `-GitHubRepoUrl <url>` | Temporarily override the GitHub repository |
| `-BranchName <branch>` | Temporarily override the release branch |
| `-SkipPackages` | Skip packaging and reuse existing same-version artifacts; missing files are an error |
| `-SkipUpload` | Do not create or upload a release; a token is not required in this mode |
| `-SkipPush` | Do not push commits or tags; only commit, package, and upload |
| `-DryRun` | Read-only preview: changed files, version, artifact paths, token status |
| `-UpdateDocs` | Sync only the config variable tables; no commit, packaging, or push |
| `-NoDocsUpdate` | Skip documentation sync during a release run |
| `-NoPause` | Do not wait for Enter at the end |

## 6. Common recipes

```powershell
# Preview: what would be committed, the version, the artifact paths
.\release-github.ps1 -DryRun
.\release-github.ps1 -CreateRepository -UpdateRepository  # Create or sync repository metadata only
.\release-github.ps1 -UpdateRepository                    # Sync description and topics only

# Full release: commit + dual push + tag + release
$env:GITHUB_TOKEN = 'ghp_xxxxxxxx'
.\release-github.ps1 -Publish

# Code sync only: no packaging, no release
.\release-github.ps1 -Publish -SkipPackages -SkipUpload -Message 'chore: sync code'

# Reuse existing artifacts and re-upload the release
.\release-github.ps1 -Publish -SkipPackages

# Package and upload only; do not push
.\release-github.ps1 -Publish -SkipPush

# Publish to a different repository once
.\release-github.ps1 -Publish -GitHubRepoUrl https://github.com/other/winmux.git
```

The release summary lists the GitHub Release page and a verified download link for each uploaded asset. For prereleases such as `-alpha` builds, use the version link printed by the script.

## 7. Packaging only, without uploading

Call the scripts under `scripts\` directly and change their parameters. All three read the same final version from MSBuild.

### 7.1 Publish folder (framework-dependent)

```powershell
.\scripts\publish.ps1
.\scripts\publish.ps1 -SelfContained                       # carries its own runtime
.\scripts\publish.ps1 -Destination .\dist\my-build         # custom folder
.\scripts\publish.ps1 -NoArchive                           # folder only
.\scripts\publish.ps1 -Offline                             # ignore unreachable feeds, disable audit and ReadyToRun
```

Output: `dist\WinMux-<version>-win-x64\` (flat folder; `WinMux.PaneHost.exe` must sit next to `WinMux.exe`) and a matching ZIP.

### 7.2 Portable package (self-contained)

```powershell
.\scripts\package-portable.ps1
.\scripts\package-portable.ps1 -Offline
.\scripts\package-portable.ps1 -Destination .\artifacts\portable\my-build
.\scripts\package-portable.ps1 -NoArchive
```

Output: `artifacts\portable\WinMux-<version>-portable-win-x64\`, the matching `.zip`, and `.zip.sha256.txt`.
The script checks `coreclr.dll` / `hostfxr.dll` / `hostpolicy.dll` and reads the archive back to confirm the launcher and main executable are inside.

### 7.3 Installer (Inno Setup)

```powershell
# Prepare the publish folder first (default dist\WinMux-<version>-win-x64)
.\scripts\publish.ps1

# Point at the compiler and the source folder
.\scripts\build-installer.ps1 -SourceDirectory .\dist\WinMux-<version>-win-x64 -Iscc C:\path\to\ISCC.exe
```

`-SourceDirectory` must be the framework-dependent folder produced by `publish.ps1` (the installer is designed for that layout and checks for the .NET 10 desktop runtime at startup). If `ISCC.exe` is missing, run `scripts\install-inno-setup.ps1 -Destination <folder>` first to download the pinned version.

### 7.4 Combined build

```powershell
# Portable + installer, fully offline
.\scripts\package-portable.ps1 -Offline
.\scripts\publish.ps1 -Offline
.\scripts\build-installer.ps1 -SourceDirectory .\dist\WinMux-<version>-win-x64 -Iscc .\artifacts\tools\inno\ISCC.exe
```

## 8. Versions and tags

- With no pinned version, MinVer derives the base version and suffix from Git tag history;
- With no tags at all, the version looks like `0.0.0-alpha.0.N`, and the release is marked as a pre-release by default;
- For a clean version such as `0.8.3`, tag the current commit `v0.8.3` before releasing;
- The release script creates an annotated tag `v<version>` with the message `Release v<version>`;
- If GitHub already has the same tag pointing at another commit, the script fails and asks you to delete the remote tag first, so artifacts and tags never disagree.

## 9. Re-runs and idempotency

- With no new changes you can run again: the commit step is skipped and the current version is rebuilt or re-uploaded;
- If the release exists: the title and notes are updated, same-named assets are deleted and uploaded again;
- With `$ConfigReplaceAssets = $false`, an existing release is an error;
- `-SkipPackages` fails when the expected artifacts are missing, instead of uploading nothing;
- After uploading, the script verifies every asset appears in the upload results and fails if one is missing.

## 10. Documentation sync

A release run performs one sync before the commit step. It can also run on its own:

```powershell
.\release-github.ps1 -UpdateDocs
```

Rules:

- The source of truth is the script config block: variable names and the raw default after the equals sign;
- Only the second column of a variable table is rewritten; description columns stay hand-written;
- The first column must be a single variable (such as `$ConfigXxx`); rows combining several variables are never auto-updated;
- Variables in `$ConfigDocsRedactedVariables` are always skipped; `$ConfigPrimaryRepoUrl` is protected by default;
- File encoding and line endings are preserved, and unchanged files are not rewritten;
- `-NoDocsUpdate` skips the sync for one release run; `-UpdateDocs` never commits, packages, or pushes.

## 11. Artifact locations

| Artifact | Path |
| --- | --- |
| Portable folder | `artifacts\portable\WinMux-<version>-portable-win-x64\` |
| Portable ZIP / checksum | `artifacts\portable\WinMux-<version>-portable-win-x64.zip`, `.zip.sha256.txt` |
| Publish folder (framework-dependent) | `dist\WinMux-<version>-win-x64\` |
| Installer / checksum | `dist\WinMux-<version>-win-x64-setup.exe`, `.exe.sha256.txt` |

`dist/` and `artifacts/` are both in `.gitignore` and never reach a commit.

## 12. Troubleshooting

**The script stops with "change `$ConfigGitHubRepoUrl` first"**
The placeholder is still in place. Set your repository, or pass `-GitHubRepoUrl` for a one-off run.

**Uploads return 401 / 403**
The token is missing, expired, or under-scoped. Classic tokens need `repo`; fine-grained tokens need `Contents: Read and write` on the repository. A corporate proxy blocking `api.github.com` also shows up as 403.

**git push asks for a password or fails**
The script sets `GIT_TERMINAL_PROMPT=0`, so it never hangs on credential prompts. HTTPS pushes are retried with the token; SSH URLs rely on your local SSH keys.

**The remote URL changed back**
The `github` remote is always aligned with `$ConfigGitHubRepoUrl`. The primary remote is only added when missing; an existing URL is never overwritten. Edit the config block to change it.

**Inno Setup download fails**
`install-inno-setup.ps1` verifies a pinned SHA256 and the publisher signature. On restricted networks, install Inno Setup 7 manually and point `$ConfigIsccPath` at `ISCC.exe`.

**Packaging fails while replacing files**
Close any running WinMux and retry. The portable script moves the old folder aside first and attempts to restore it on failure.

**The public repository has no `release-github.ps1`**
This is expected: the script contains an internal address and a local commit identity and is ignored by `.gitignore`. Public users should call the generic scripts under `scripts\`.

**Unexpected files appear in the commit**
Check `.gitignore` first. Build output, `*.exe`, `*.dll`, `*.zip`, `*.log`, `artifacts/`, and `dist/` are ignored; add any new local script to the ignore list as well.

## 13. Security and ignore rules

- Keep tokens in environment variables only; never write them into scripts or commits;
- `release-github.ps1` and `git-commit-push.ps1` are untracked and ignored; the local files remain on disk;
- Internal repository addresses and local cache paths only appear in ignored private scripts or the local environment;
- Before publishing, confirm `git status` shows no `dist/`, `artifacts/`, tokens, or private scripts.

## 14. Related documents

- Project overview and script list: [README.md](../README.md) · [English README](../README.en.md)
- Chinese version: [发布脚本配置与打包说明.md](发布脚本配置与打包说明.md)
