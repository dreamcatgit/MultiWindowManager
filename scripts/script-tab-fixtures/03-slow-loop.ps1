<#
.SYNOPSIS
    脚本 Tab 人工验收夹具 03: 长时间运行, 用于停止与重启测试.

.DESCRIPTION
    每秒打印一次时间戳, 直到被 Ctrl+C 或工具栏 Stop 终止.
    死循环意味着必须显式停止才会结束, 满足"不得自动闪退"的约定.
#>
$ErrorActionPreference = 'Stop'

Write-Host '03-slow-loop: 每秒打印一次, 直到被 Ctrl+C 或 Stop 按钮停止.' -ForegroundColor Cyan
$tick = 0
while ($true) {
    $tick++
    $now = Get-Date -Format 'HH:mm:ss'
    Write-Host ("[{0}] 第 {1} 次心跳 {2}" -f 'tick', $tick, $now)
    Start-Sleep -Seconds 1
}
