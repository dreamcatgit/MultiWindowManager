<#
.SYNOPSIS
    脚本 Tab 人工验收夹具: PowerShell 模块, 用于验证 Import-Module 启动方式.

.DESCRIPTION
    .psm1 不能通过 -File 运行; 脚本 Tab 会以
    -Command "Import-Module '<路径>'" 方式导入, 导入后函数应留在当前会话中.
    在 Tab 里执行 Get-WinMuxDemoGreeting 或 Show-WinMuxDemoInfo 验证.
#>
function Get-WinMuxDemoGreeting {
    param(
        [string]$Name = 'world'
    )
    return "hello $Name from tools-demo module"
}

function Show-WinMuxDemoInfo {
    return "模块已导入, 路径 = $($MyInvocation.MyCommand.Path)"
}

Export-ModuleMember -Function Get-WinMuxDemoGreeting, Show-WinMuxDemoInfo
