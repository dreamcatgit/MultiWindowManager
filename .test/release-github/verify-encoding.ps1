# 在隔离仓库验证提交、日志和请求正文的中文编码，不访问远端。
param([switch]$NoPause)
$ErrorActionPreference = 'Stop'
$failure = $null
$initialConsoleEncoding = [Console]::OutputEncoding
$fixture = Join-Path $PSScriptRoot ('repo-' + [guid]::NewGuid().ToString('N'))
try {
    $scriptPath = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../release-github.ps1'))
    $tokens = $null
    $parseErrors = $null
    $ast = [Management.Automation.Language.Parser]::ParseFile($scriptPath, [ref]$tokens, [ref]$parseErrors)
    if ($parseErrors.Count) { throw ($parseErrors | Out-String) }
    foreach ($name in @('Invoke-GitCommand', 'New-RepositoryCommit', 'Get-ReleaseBody', 'Invoke-GitHubRest')) {
        $definition = $ast.Find({param($node)
            $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $name
        }, $true)
        if (-not $definition) { throw "找不到被测函数：$name" }
        . ([scriptblock]::Create($definition.Extent.Text))
    }
    $ConfigProjectDir = $fixture
    $ConfigCommitTitle = 'chore: 自动提交'
    $ConfigReleaseNotes = ''
    $ConfigGitHubApiRoot = 'https://example.invalid'
    $ConfigUserAgent = 'encoding-test'
    New-Item -ItemType Directory -Path $fixture | Out-Null
    [Console]::OutputEncoding = [Text.Encoding]::GetEncoding(936)
    [void](Invoke-GitCommand -Arguments @('init'))
    [void](Invoke-GitCommand -Arguments @('config', 'user.name', '中文开发者'))
    [void](Invoke-GitCommand -Arguments @('config', 'user.email', 'test@example.invalid'))
    [void](Invoke-GitCommand -Arguments @('config', 'commit.gpgsign', 'false'))
    [void](Invoke-GitCommand -Arguments @('config', 'core.hooksPath', (Join-Path $fixture 'no-hooks')))
    [void](Invoke-GitCommand -Arguments @('config', 'i18n.logOutputEncoding', 'gbk'))
    [IO.File]::WriteAllText((Join-Path $fixture '.gitignore'), ".test/`n", [Text.UTF8Encoding]::new($false))
    [IO.File]::WriteAllText((Join-Path $fixture '说明.txt'), '中文文件内容', [Text.UTF8Encoding]::new($false))
    $Message = "修复中文乱码与滚动条`n`n说明：保留中文、引号`"测试`"与表情🙂"
    if (-not (New-RepositoryCommit 6> $null)) { throw '未创建测试提交' }
    if ([Console]::OutputEncoding.CodePage -ne 936) { throw '没有还原调用方的控制台编码' }
    $result = Invoke-GitCommand -Arguments @('log', '-1', '--format=%B')
    if ($result.Output -cne $Message) { throw "提交说明往返不一致：$($result.Output)" }
    if ((Invoke-GitCommand -Arguments @('log', '-1', '--format=%an')).Output -cne '中文开发者') { throw '作者中文读取错误' }

    # 使用独立的 UTF-8 解码器读取 Git 原始提交，避免读写双方犯相同编码错误而误通过。
    $processInfo = New-Object Diagnostics.ProcessStartInfo
    $processInfo.FileName = (Get-Command git -CommandType Application | Select-Object -First 1).Source
    $processInfo.Arguments = '-C "' + $fixture + '" cat-file commit HEAD'
    $processInfo.UseShellExecute = $false
    $processInfo.CreateNoWindow = $true
    $processInfo.RedirectStandardOutput = $true
    $processInfo.StandardOutputEncoding = [Text.UTF8Encoding]::new($false, $true)
    $process = [Diagnostics.Process]::Start($processInfo)
    try {
        $rawCommit = $process.StandardOutput.ReadToEnd()
        $process.WaitForExit()
        if ($process.ExitCode -ne 0 -or -not $rawCommit.Contains($Message)) { throw 'Git 原始提交字节不是预期的 UTF-8 中文' }
    }
    finally { $process.Dispose() }
    if (@(Get-ChildItem (Join-Path $fixture '.test/release-github') -Filter 'commit-*.txt').Count) { throw '提交说明临时文件未清理' }
    [Console]::OutputEncoding = $initialConsoleEncoding
    Write-Host '通过：GBK 控制台下中文作者、多行提交、引号、表情及原始 UTF-8 字节验证'

    [Console]::OutputEncoding = [Text.Encoding]::GetEncoding(936)
    $control = & git -c i18n.logOutputEncoding=utf-8 -C $fixture log -1 --format=%B
    if (($control -join "`n").Trim() -ceq $Message) { throw '对照失败：未复现原始 Git 输出解码问题' }
    [Console]::OutputEncoding = [Text.Encoding]::GetEncoding(936)
    $body = Get-ReleaseBody -Version '0.0.0-test' -Packages @([pscustomobject]@{ Name = '便携包.zip'; Size = 1024; Hash = 'test' })
    if (-not $body.Contains('修复中文乱码与滚动条') -or -not $body.Contains('本次变更')) { throw '发布说明中的 Git 中文丢失' }
    # 捕获生产函数交给 HTTP 层的请求，不发起网络请求。
    function Invoke-RestMethod {
        param($Method, $Uri, $Headers, $ErrorAction, $ContentType, $Body)
        [pscustomobject]@{ ContentType = $ContentType; Bytes = $Body }
    }
    $response = Invoke-GitHubRest -Method POST -Path '/test' -Body @{ name = '中文标题'; body = $body }
    if ($response.Bytes -isnot [byte[]]) { throw 'HTTP 正文未明确编码为字节' }
    $decoded = [Text.UTF8Encoding]::new($false, $true).GetString($response.Bytes) | ConvertFrom-Json
    if ($decoded.name -cne '中文标题' -or $decoded.body -cne $body) { throw 'HTTP JSON 中文往返不一致' }
    if ($response.ContentType -ne 'application/json; charset=utf-8') { throw 'HTTP 编码声明不一致' }
    [Console]::OutputEncoding = $initialConsoleEncoding
    Write-Host '通过：发布说明 Git 中文与 GitHub JSON 请求 UTF-8 字节验证'
    [Console]::OutputEncoding = [Text.Encoding]::GetEncoding(936)
    $result = Invoke-GitCommand -Arguments @('rev-parse', '--verify', 'not-a-ref') -AllowFailure
    if ($result.ExitCode -eq 0 -or [Console]::OutputEncoding.CodePage -ne 936) { throw '失败退出码或编码恢复错误' }
    [Console]::OutputEncoding = $initialConsoleEncoding
    Write-Host ("全部通过：PowerShell " + $PSVersionTable.PSVersion)
}
catch { $failure = $_; [Console]::OutputEncoding = $initialConsoleEncoding; Write-Host $_ -ForegroundColor Red }
finally {
    [Console]::OutputEncoding = $initialConsoleEncoding
    if (-not $NoPause) { Read-Host '按回车退出' | Out-Null }
}
if ($failure) { exit 1 }
exit 0
