using WinMux.Shell.Scripts;

namespace WinMux.Shell.Tests.Scripts;

/// <summary>验证脚本终端的 PowerShell 选择规则。</summary>
public sealed class ScriptShellResolverTests
{
    /// <summary>模拟 PATH 中没有 PowerShell，验证默认脚本仍能找到系统自带的解释器。</summary>
    [Theory]
    [InlineData("pwsh")]
    [InlineData("windows-powershell")]
    public void Missing_shell_on_path_uses_windows_powershell(string preference)
    {
        if (!OperatingSystem.IsWindows()) return;

        var expected = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        Assert.True(File.Exists(expected), $"未找到系统自带的 Windows PowerShell：{expected}");
        Assert.Equal(expected, ScriptShellResolver.Resolve(preference, searchPath: ""));
    }
}
