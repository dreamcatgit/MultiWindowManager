<#
.SYNOPSIS
    脚本 Tab 人工验收夹具 05: 路径和文件名都包含空格.

.DESCRIPTION
    用于验证含空格路径在 -File 启动方式下不会被截断, 以及 Tab 标题是否正常.
#>
$ErrorActionPreference = 'Stop'

Write-Host '05-with space: 文件名与所在目录都含空格.' -ForegroundColor Green
Write-Host ("脚本路径 = {0}" -f $PSCommandPath)
Write-Host ("当前目录 = {0}" -f (Get-Location).Path)
Read-Host '确认路径完整未被截断后按回车退出' | Out-Null

exit 0
