# 验证复制发布、目录占用、覆盖保护和失败清理，使用独立测试目录。
param([switch]$NoPause)
$ErrorActionPreference = 'Stop'
$failure = $null
$fixture = Join-Path $PSScriptRoot ([guid]::NewGuid().ToString('N'))
try {
    $scriptPath = Join-Path $PSScriptRoot '../../scripts/package-portable.ps1'
    $parseErrors = $null
    $tokens = $null
    $ast = [Management.Automation.Language.Parser]::ParseFile(
        (Resolve-Path $scriptPath), [ref]$tokens, [ref]$parseErrors)
    if ($parseErrors.Count) { throw ($parseErrors | Out-String) }
    $definition = $ast.Find({param($node)
        $node -is [Management.Automation.Language.FunctionDefinitionAst] -and
        $node.Name -eq 'Install-PackageDirectory'
    }, $true)
    . ([scriptblock]::Create($definition.Extent.Text))
    New-Item -ItemType Directory -Path $fixture | Out-Null
    $source = Join-Path $fixture 'stage/source'
    $target = Join-Path $fixture 'target'
    New-Item -ItemType Directory -Path "$source/nested/empty" -Force | Out-Null
    [IO.File]::WriteAllText("$source/app.dll", 'new app')
    [IO.File]::WriteAllText("$source/nested/config.txt", '中文内容')
    # 目录句柄不共享删除权限，证明整体移动失败，而复制发布仍可成功。
    $env:TMP = $PSScriptRoot
    $env:TEMP = $PSScriptRoot
    Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
// 仅用于回归测试的目录占用句柄。
public static class PackageDirectoryLock {
    // 打开目录但不共享删除权限，模拟扫描器或目录监视器的占用。
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern SafeFileHandle CreateFileW(string path, uint access, uint share,
        IntPtr security, uint disposition, uint flags, IntPtr template);
}
"@
    $handle = [PackageDirectoryLock]::CreateFileW($source, 2147483648, 3, [IntPtr]::Zero, 3, 0x02000000, [IntPtr]::Zero)
    if ($handle.IsInvalid) { throw '无法建立目录占用的测试前提' }
    try {
        $moveBlocked = $false
        try { [IO.Directory]::Move($source, (Join-Path $fixture 'moved')) } catch { $moveBlocked = $true }
        if (-not $moveBlocked) { throw '对照失败：目录占用未能阻止整体重命名' }
        Install-PackageDirectory $source $target
    }
    finally { $handle.Dispose() }
    if ([IO.File]::ReadAllText("$target/nested/config.txt") -ne '中文内容') { throw '复制内容不一致' }
    if (-not (Test-Path "$target/nested/empty")) { throw '空目录丢失' }
    if (-not (Test-Path "$source/app.dll")) { throw '新包暂存来源未保留' }
    Write-Host '通过：目录锁对照、完整复制、空目录和源包保留'
    $refused = $false
    try { Install-PackageDirectory $source $target } catch { $refused = $true }
    if (-not $refused -or [IO.File]::ReadAllText("$target/app.dll") -ne 'new app') { throw '覆盖保护失败' }
    Write-Host '通过：已有目录拒绝覆盖'
    $locked = [IO.File]::Open("$source/app.dll", 'Open', 'ReadWrite', 'None')
    $failedTarget = Join-Path $fixture 'failed'
    try {
        $refused = $false
        try { Install-PackageDirectory $source $failedTarget } catch { $refused = $true }
        if (-not $refused -or (Test-Path $failedTarget)) { throw '失败后残留不完整目标目录' }
    }
    finally { $locked.Dispose() }
    Write-Host '通过：文件独占时拒绝发布并清理不完整目录'
    # 直接执行生产脚本中的替换事务，验证旧包回滚和用户数据迁移。
    $scriptText = [IO.File]::ReadAllText((Resolve-Path $scriptPath))
    $transactionStart = $scriptText.IndexOf('    $oldMoved = $false')
    $transactionEnd = $scriptText.IndexOf('    Write-Host ("便携文件夹：', $transactionStart)
    $transaction = [scriptblock]::Create($scriptText.Substring($transactionStart, $transactionEnd - $transactionStart))
    $moveDefinition = $ast.Find({param($node)
        $node -is [Management.Automation.Language.FunctionDefinitionAst] -and
        $node.Name -eq 'Move-PackageDirectory'
    }, $true)
    . ([scriptblock]::Create($moveDefinition.Extent.Text))

    # 每个事务案例均在自己的 .test 子目录中运行。
    function Test-PackageTransaction {
        param([string]$CaseRoot, [switch]$BlockNewFile)
        $stageRoot = Join-Path $CaseRoot 'stage'
        $Destination = Join-Path $stageRoot 'new'
        $finalDestination = Join-Path $CaseRoot 'current'
        $backup = Join-Path $stageRoot 'previous'
        $name = 'package'
        $keepStage = $false
        New-Item -ItemType Directory -Path $Destination, "$finalDestination/data" -Force | Out-Null
        [IO.File]::WriteAllText("$finalDestination/app.dll", 'old app')
        [IO.File]::WriteAllText("$finalDestination/data/session.toml", 'user session')
        [IO.File]::WriteAllText("$Destination/app.dll", 'new app')
        $fileLock = $null
        if ($BlockNewFile) {
            $fileLock = [IO.File]::Open("$Destination/app.dll", 'Open', 'ReadWrite', 'None')
        }
        $transactionFailed = $false
        try { . $transaction } catch { $transactionFailed = $true }
        finally { if ($fileLock) { $fileLock.Dispose() } }
        if ($transactionFailed -ne [bool]$BlockNewFile) { throw '事务成功与失败的结果不符' }
        $expected = if ($BlockNewFile) { 'old app' } else { 'new app' }
        if ([IO.File]::ReadAllText("$finalDestination/app.dll") -ne $expected) { throw '最终程序版本错误' }
        if ([IO.File]::ReadAllText("$finalDestination/data/session.toml") -ne 'user session') { throw '用户数据丢失' }
        if ($BlockNewFile -and -not $keepStage) { throw '失败后未保留暂存目录' }
    }
    Test-PackageTransaction (Join-Path $fixture 'successful-transaction')
    Test-PackageTransaction (Join-Path $fixture 'failed-transaction') -BlockNewFile
    Write-Host '通过：实际替换事务的数据迁移、失败回滚及暂存保留'

}
catch { $failure = $_; Write-Host $_ -ForegroundColor Red }
finally {
    # 测试产物保留在 .test 内，便于复核，不递归删除外部路径。
    if (-not $NoPause) { Read-Host '按回车退出' | Out-Null }
}
if ($failure) { exit 1 }
exit 0
