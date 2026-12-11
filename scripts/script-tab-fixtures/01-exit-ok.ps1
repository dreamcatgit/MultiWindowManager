<#
.SYNOPSIS
    脚本 Tab 人工验收夹具 01: 正常结束, 退出码 0.

.DESCRIPTION
    先打印一行提示, 再等待手动回车; 回车后以退出码 0 结束.
    等待按键同时满足两条要求:
      1. 可以在 Tab 徽标上观察 running -> exit 0 的变化;
      2. 脚本不会自行闪退, 必须手动按键才退出.
#>
$ErrorActionPreference = 'Stop'

Write-Host '01-exit-ok: 本脚本将以退出码 0 结束.' -ForegroundColor Green
Write-Host '此时该 Tab 的徽标应为 running.'
Read-Host '在验收清单对应步骤完成后按回车, 进程退出, 徽标应变为 exit 0' | Out-Null

exit 0
