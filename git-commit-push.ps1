param(
    [string]$Message,
    [string]$RepoUrl,
    [string]$BranchName,
    [switch]$NoPause
)

# ==================== 可直接修改的配置区 ====================
# 远端仓库地址：首次上传时会在该地址创建对应分支。
$ConfigRepoUrl = 'http://192.168.1.244:8811/root/MultiWindowManager.git'
# 远端名称：脚本会在缺失时自动添加，在地址不一致时自动更新。
$ConfigRemoteName = 'origin'
# 目标分支名称。
$ConfigBranchName = 'master'
# 默认提交描述前缀，默认描述由“前缀 + 当前时间”组成。
$ConfigCommitTitle = 'chore: 自动提交'
# 仓库缺少 git 身份时写入的本地提交者信息。
$ConfigGitUserName = 'root'
$ConfigGitUserEmail = 'root@localhost'
# 要提交的项目目录，默认脚本所在目录（即仓库根目录）。
$ConfigProjectDir = $PSScriptRoot
# ==========================================================

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

# 命令行参数优先于配置区变量。
if ($RepoUrl) { $ConfigRepoUrl = $RepoUrl }
if ($BranchName) { $ConfigBranchName = $BranchName }

<#
.SYNOPSIS
    在项目目录中执行 git 命令并收集输出。
.PARAMETER Arguments
    传给 git 的参数数组。
.PARAMETER AllowFailure
    指定后非零退出码不抛出异常，由调用方自行判断。
.OUTPUTS
    PSCustomObject，包含 ExitCode（退出码）与 Output（标准输出和标准错误的合并文本）。
#>
function Invoke-GitCommand {
    param(
        [Parameter(Mandatory = $true)][string[]]$Arguments,
        [switch]$AllowFailure
    )

    # Windows PowerShell 5.1 下原生命令写入标准错误会受错误偏好影响，这里临时改为 Continue，只以退出码判断结果。
    $previousPreference = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $output = & git -C $ConfigProjectDir @Arguments 2>&1
        $exitCode = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $previousPreference
    }

    $text = ($output | ForEach-Object { [string]$_ }) -join "`n"
    if ($exitCode -ne 0 -and -not $AllowFailure) {
        throw ("git {0} 执行失败（退出码 {1}）：{2}{3}" -f ($Arguments -join ' '), $exitCode, [Environment]::NewLine, $text.Trim())
    }

    [pscustomobject]@{
        ExitCode = $exitCode
        Output   = $text.Trim()
    }
}

<#
.SYNOPSIS
    确保项目目录是 git 仓库，且默认分支为配置的目标分支。
#>
function Initialize-Repository {
    if (Test-Path -LiteralPath (Join-Path $ConfigProjectDir '.git')) {
        return
    }

    Write-Host "未检测到 git 仓库，正在初始化：$ConfigProjectDir" -ForegroundColor Yellow
    $initResult = Invoke-GitCommand -Arguments @('init') -AllowFailure
    if ($initResult.ExitCode -ne 0) {
        throw "git 仓库初始化失败：$($initResult.Output)"
    }

    # 新仓库还没有提交，直接用 symbolic-ref 指定默认分支，兼容旧版本 git。
    $branchResult = Invoke-GitCommand -Arguments @('symbolic-ref', 'HEAD', "refs/heads/$ConfigBranchName") -AllowFailure
    if ($branchResult.ExitCode -ne 0) {
        throw "设置默认分支 $ConfigBranchName 失败：$($branchResult.Output)"
    }
}

<#
.SYNOPSIS
    切换到目标分支，分支不存在时自动创建。
#>
function Enter-TargetBranch {
    $currentResult = Invoke-GitCommand -Arguments @('symbolic-ref', '--short', '-q', 'HEAD') -AllowFailure
    $currentBranch = $currentResult.Output
    if ($currentBranch -eq $ConfigBranchName) {
        return
    }
    if ([string]::IsNullOrWhiteSpace($currentBranch)) {
        throw '当前仓库处于游离 HEAD 状态，无法自动切换分支，请手动处理后再运行。'
    }

    $existsResult = Invoke-GitCommand -Arguments @('rev-parse', '--verify', '--quiet', "refs/heads/$ConfigBranchName") -AllowFailure
    if ($existsResult.ExitCode -eq 0) {
        Write-Host "切换分支：$currentBranch -> $ConfigBranchName" -ForegroundColor Yellow
        [void](Invoke-GitCommand -Arguments @('checkout', $ConfigBranchName))
    }
    else {
        Write-Host "创建并切换到分支：$ConfigBranchName" -ForegroundColor Yellow
        [void](Invoke-GitCommand -Arguments @('checkout', '-b', $ConfigBranchName))
    }
}

<#
.SYNOPSIS
    添加或更新远端地址，保证推送目标与配置一致。
#>
function Set-RepositoryRemote {
    $existingResult = Invoke-GitCommand -Arguments @('remote', 'get-url', $ConfigRemoteName) -AllowFailure
    if ($existingResult.ExitCode -ne 0) {
        if ([string]::IsNullOrWhiteSpace($ConfigRepoUrl)) {
            throw "未找到远端 $ConfigRemoteName，且配置区未提供远端地址。"
        }
        [void](Invoke-GitCommand -Arguments @('remote', 'add', $ConfigRemoteName, $ConfigRepoUrl))
        Write-Host "已添加远端：$ConfigRemoteName -> $ConfigRepoUrl"
        return
    }

    if ([string]::IsNullOrWhiteSpace($ConfigRepoUrl)) {
        return
    }
    if ($existingResult.Output -ne $ConfigRepoUrl) {
        Write-Warning "远端 $ConfigRemoteName 原地址为 $($existingResult.Output)，已更新为 $ConfigRepoUrl"
        [void](Invoke-GitCommand -Arguments @('remote', 'set-url', $ConfigRemoteName, $ConfigRepoUrl))
    }
}

<#
.SYNOPSIS
    仓库缺少提交者身份时写入配置区中的本地身份信息。
#>
function Set-RepositoryIdentity {
    $userName = (Invoke-GitCommand -Arguments @('config', 'user.name') -AllowFailure).Output
    if ([string]::IsNullOrWhiteSpace($userName)) {
        [void](Invoke-GitCommand -Arguments @('config', 'user.name', $ConfigGitUserName))
        Write-Host "已设置本地提交者 user.name = $ConfigGitUserName"
    }

    $userEmail = (Invoke-GitCommand -Arguments @('config', 'user.email') -AllowFailure).Output
    if ([string]::IsNullOrWhiteSpace($userEmail)) {
        [void](Invoke-GitCommand -Arguments @('config', 'user.email', $ConfigGitUserEmail))
        Write-Host "已设置本地提交者 user.email = $ConfigGitUserEmail"
    }
}

<#
.SYNOPSIS
    暂存全部改动并创建提交，提交描述可来自 -Message 参数或交互输入。
.OUTPUTS
    布尔值，说明本次是否创建了新的提交。
#>
function New-RepositoryCommit {
    [void](Invoke-GitCommand -Arguments @('add', '--all'))

    $stagedResult = Invoke-GitCommand -Arguments @('diff', '--cached', '--quiet') -AllowFailure
    $hasStagedChanges = ($stagedResult.ExitCode -ne 0)
    $headResult = Invoke-GitCommand -Arguments @('rev-parse', '--verify', '--quiet', 'HEAD') -AllowFailure
    $hasCommit = ($headResult.ExitCode -eq 0)

    if (-not $hasStagedChanges) {
        if (-not $hasCommit) {
            throw '当前仓库没有任何可提交内容，已中止推送。'
        }
        Write-Host '没有新的改动需要提交，继续检查远端同步状态。' -ForegroundColor Yellow
        return $false
    }

    $commitMessage = $Message
    if ([string]::IsNullOrWhiteSpace($commitMessage)) {
        $defaultMessage = '{0} {1}' -f $ConfigCommitTitle, (Get-Date -Format 'yyyy-MM-dd HH:mm:ss')
        $inputMessage = Read-Host "请输入提交描述（直接回车使用默认：$defaultMessage）"
        if ([string]::IsNullOrWhiteSpace($inputMessage)) {
            $commitMessage = $defaultMessage
        }
        else {
            $commitMessage = $inputMessage.Trim()
        }
    }

    [void](Invoke-GitCommand -Arguments @('commit', '--message', $commitMessage))
    Write-Host "已提交：$commitMessage" -ForegroundColor Green
    return $true
}

<#
.SYNOPSIS
    推送目标分支到远端，并建立上游跟踪关系。
#>
function Send-RepositoryBranch {
    Write-Host "正在推送到 $ConfigRemoteName/$ConfigBranchName ..."
    $pushResult = Invoke-GitCommand -Arguments @('push', '--set-upstream', $ConfigRemoteName, $ConfigBranchName) -AllowFailure
    if ($pushResult.ExitCode -ne 0) {
        throw ("推送失败（退出码 {0}）：{1}{2}" -f $pushResult.ExitCode, [Environment]::NewLine, $pushResult.Output)
    }
    if ($pushResult.Output) {
        Write-Host $pushResult.Output
    }
    Write-Host "推送完成：$ConfigBranchName 已同步到 $ConfigRepoUrl" -ForegroundColor Green
}

$exitCode = 0
try {
    if (-not (Get-Command git -CommandType Application -ErrorAction SilentlyContinue)) {
        throw '未找到 git 命令，请先安装 Git 并加入 PATH。'
    }
    if (-not (Test-Path -LiteralPath $ConfigProjectDir -PathType Container)) {
        throw "项目目录不存在：$ConfigProjectDir"
    }

    Initialize-Repository
    Enter-TargetBranch
    Set-RepositoryRemote
    Set-RepositoryIdentity
    [void](New-RepositoryCommit)
    Send-RepositoryBranch
}
catch {
    $exitCode = 1
    Write-Host $_.Exception.Message -ForegroundColor Red
}
finally {
    # 防闪退：无论成功或失败都等待手动按键后退出。
    if (-not $NoPause) { [void](Read-Host '按 Enter 退出') }
}
exit $exitCode
