<#
.SYNOPSIS
    脚本 Tab 人工验收夹具 02: 非零退出码.

.DESCRIPTION
    等待手动回车后以退出码 3 结束, 用于确认失败徽标为红色且显示真实退出码.
#>
$ErrorActionPreference = 'Stop'

Write-Host '02-exit-fail: 本脚本将以退出码 3 结束.' -ForegroundColor Yellow
Read-Host '按回车, 进程应以退出码 3 结束, 徽标应变为 exit 3 且为红色' | Out-Null

exit 3
