using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using WinMux.Shell.Chrome;
using WinMux.Shell.Cwd;
using WinMux.Shell.Localization;

namespace WinMux.Shell;

/// <summary>显示各 Shell 的工作目录集成状态并提供安装入口。</summary>
internal sealed class CwdIntegrationWindow : Window
{
    private readonly ProfileInstaller _installer;
    private readonly StackPanel _results = new() { Spacing = 8 };
    private readonly Button _install = new() { Content = Loc.T("Install Windows integrations", "安装 Windows 集成"), HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };

    /// <summary>使用当前应用主题构建工作目录设置弹窗。</summary>
    public CwdIntegrationWindow(ProfileInstaller installer, ProfileInstallationReport report)
    {
        _installer = installer;
        Title = Loc.T($"{ProductIdentity.DisplayName} working-directory setup", $"{ProductIdentity.DisplayName} 工作目录设置");
        Width = 680;
        Height = 520;
        MinWidth = 520;
        MinHeight = 360;
        ShowInTaskbar = false;
        Background = Palette.DialogBrush;

        var explanation = new TextBlock
        {
            Text = Loc.T("WinMux can only restore PowerShell and WSL to their latest directory when the shell reports it. " +
                         "The installer appends a marked import and backs up existing Windows profiles; WSL remains a manual step.",
                "只有在 Shell 主动报告时，WinMux 才能把 PowerShell 和 WSL 还原到最近使用的目录。"
                + "安装程序会追加一段带标记的导入语句，并备份现有的 Windows 配置文件；WSL 仍需手动设置。"),
            TextWrapping = TextWrapping.Wrap,
            Foreground = Palette.TextBrush,
        };
        _install.Click += (_, _) => Refresh(_installer.Install());
        var close = new Button { Content = Loc.T("Close", "关闭"), HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
        close.Click += (_, _) => Close();

        var panel = new StackPanel
        {
            Margin = new Thickness(18),
            Spacing = 14,
            Children = { explanation, _install, _results },
        };
        _install.Classes.Add(Chrome.Theme.DialogButton);
        close.Classes.Add(Chrome.Theme.DialogButton);
        var footer = new Border
        {
            Background = Palette.DialogFooterBrush,
            Padding = new Thickness(18, 10),
            Child = close,
        };
        DockPanel.SetDock(footer, Dock.Bottom);
        Content = new DockPanel { Children = { footer, new ScrollViewer { Content = panel } } };
        Refresh(report);
    }

    /// <summary>刷新集成状态及安装按钮的可用性。</summary>
    private void Refresh(ProfileInstallationReport report)
    {
        _results.Children.Clear();
        foreach (var status in report.Shells)
        {
            var state = status.State switch
            {
                ProfileInstallState.Installed or ProfileInstallState.AlreadyInstalled => Loc.T("ready", "已就绪"),
                ProfileInstallState.ManualActionRequired => Loc.T("manual step", "需手动操作"),
                ProfileInstallState.Failed => Loc.T("failed", "失败"),
                _ => Loc.T("not installed", "未安装"),
            };
            _results.Children.Add(new TextBlock
            {
                Text = $"{DisplayName(status.Shell)} — {state}\n{status.Message}",
                TextWrapping = TextWrapping.Wrap,
                Foreground = status.State == ProfileInstallState.Failed ? Palette.DangerBrush : Palette.TextBrush,
            });
        }

        _install.IsEnabled = report.Shells.Any(status =>
            status.Shell != CwdProfileShell.WslBash &&
            status.State is ProfileInstallState.NotInstalled or ProfileInstallState.Failed);
    }

    /// <summary>返回集成状态列表中显示的 Shell 名称。</summary>
    private static string DisplayName(CwdProfileShell shell) => shell switch
    {
        CwdProfileShell.WindowsPowerShell => "Windows PowerShell 5.1",
        CwdProfileShell.PowerShell => "PowerShell 7+",
        CwdProfileShell.CommandPrompt => Loc.T("Command Prompt", "命令提示符"),
        CwdProfileShell.WslBash => "WSL bash/zsh",
        _ => shell.ToString(),
    };
}

/// <summary>Records that each missing shell's warning has been shown; the palette can reopen it.</summary>
internal static class CwdIntegrationOnboarding
{
    public static string StatePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WinMux",
        "cwd-onboarding-v1.txt");

    public static IReadOnlyList<CwdProfileShell> Unseen(ProfileInstallationReport report)
    {
        HashSet<string> seen;
        try
        {
            seen = File.Exists(StatePath)
                ? File.ReadAllLines(StatePath).ToHashSet(StringComparer.Ordinal)
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            seen = [];
        }

        return report.Shells
            .Where(status => status.State is not ProfileInstallState.Installed and not ProfileInstallState.AlreadyInstalled)
            .Select(status => status.Shell)
            .Where(shell => !seen.Contains(shell.ToString()))
            .Distinct()
            .ToArray();
    }

    public static void MarkSeen(IEnumerable<CwdProfileShell> shells)
    {
        try
        {
            var all = File.Exists(StatePath)
                ? File.ReadAllLines(StatePath).ToHashSet(StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal);
            foreach (var shell in shells) all.Add(shell.ToString());
            Directory.CreateDirectory(Path.GetDirectoryName(StatePath)!);
            File.WriteAllLines(StatePath, all.Order(StringComparer.Ordinal));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The warning was still visible. Failure to remember dismissal must not block WinMux.
        }
    }
}
