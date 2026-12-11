namespace WinMux.Shell.Scripts;

/// <summary>
/// 将脚本的 PowerShell 偏好解析为绝对路径，避免会话依赖启动时的 PATH。
/// </summary>
internal static class ScriptShellResolver
{
    /// <summary>优先查找默认的 PowerShell 7，缺失时使用 Windows 自带的 PowerShell。</summary>
    public static string Resolve(string? shell, string? searchPath = null)
    {
        var preference = shell?.Trim();
        var program = preference switch
        {
            null or "" or "pwsh" => "pwsh.exe",
            "powershell" or "windows-powershell" => "powershell.exe",
            var other => other,
        };

        var resolved = ExecutablePathResolver.Resolve(program, searchPath).AbsolutePath;
        if (resolved is not null) return resolved;

        if (OperatingSystem.IsWindows() &&
            (preference is null or "" or "pwsh" or "powershell" or "windows-powershell"))
        {
            // 从系统目录定位 Windows PowerShell，即使 PATH 缺少对应目录也能启动。
            var builtIn = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
            if (File.Exists(builtIn)) return builtIn;
        }

        return program;
    }
}
