<#
.SYNOPSIS
    脚本 Tab 人工验收夹具 04: 回显参数, 用于验证参数分词与引号.

.DESCRIPTION
    打印参数个数与每个参数的实际内容, 用于在运行对话框里核对
    "原始参数行 -> 分词预览 -> 真正传入脚本"三者是否一致.
    包含空格的参数应只算一个参数, 且内容原样保留.
#>
$ErrorActionPreference = 'Stop'

Write-Host ("04-args-echo: 参数个数 = {0}" -f $args.Count) -ForegroundColor Cyan
for ($index = 0; $index -lt $args.Count; $index++) {
    Write-Host ("  [{0}] <{1}>" -f $index, $args[$index])
}

Write-Host ("当前目录 = {0}" -f (Get-Location).Path)
Read-Host '核对完参数后按回车, 进程以退出码 0 结束' | Out-Null

exit 0
