using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using WinMux.Shell.Chrome;
using WinMux.Shell.Localization;
using WinMux.Shell.Update;

namespace WinMux.Shell;

/// <summary>
/// The About box: what this is, which version, whose, under what licence — and whether there is a
/// newer one, with the button that installs it.
///
/// <para>
/// Every desktop application has one and WinMux did not, which left the version in a settings row
/// and updating as two items in the Help menu, "Check for updates" and "Install update…", each a
/// one-shot command that answered in the status bar. Browsers settled how this should work long
/// ago: open About, watch it check, see it download, press restart. People look for it there.
/// </para>
///
/// <para>
/// Modeless and one at a time. The state it shows belongs to <see cref="UpdateController"/>, so
/// closing the window mid-download does not stop the download, and opening it again shows where
/// it got to.
/// </para>
/// </summary>
internal sealed class AboutWindow : Window
{
    private const double ContentWidth = 520;
    private const double SidePadding = 24;

    private readonly UpdateController _updates;
    private readonly Func<bool> _automaticChecks;
    private readonly Action _restart;
    private readonly bool _updatesEnabled;

    private readonly TextBlock _status = new()
    {
        FontWeight = FontWeight.SemiBold,
        TextWrapping = TextWrapping.Wrap,
    };

    private readonly TextBlock _detail = new()
    {
        TextWrapping = TextWrapping.Wrap,
        Foreground = Palette.MutedTextBrush,
        LineHeight = 19,
    };

    private readonly ProgressBar _progress = new()
    {
        Minimum = 0,
        Maximum = 1,
        Height = 4,
        MinHeight = 4,
        IsVisible = false,
    };

    private readonly Button _primary = new() { Classes = { "accent", Chrome.Theme.DialogButton } };
    private readonly Button _notes = new() { Content = Loc.T("What's new", "更新内容"), Classes = { Chrome.Theme.DialogButton } };

    /// <param name="updates">The update everything else in WinMux also drives.</param>
    /// <param name="automaticChecks">
    /// Whether checking on start is allowed. When it is off, opening this window does not go to
    /// the network by itself either — the setting promises no network access — and offers a button.
    /// </param>
    /// <param name="restart">Save the session and restart into the downloaded update.</param>
    /// <param name="updatesEnabled">
    /// Whether this build offers updates at all. When false, the window says so plainly instead of
    /// showing a button that could only replace this build with the upstream release.
    /// </param>
    public AboutWindow(UpdateController updates, Func<bool> automaticChecks, Action restart, bool updatesEnabled)
    {
        _updates = updates;
        _automaticChecks = automaticChecks;
        _restart = restart;
        _updatesEnabled = updatesEnabled;

        Title = Loc.T($"About {ProductIdentity.DisplayName}", $"关于 {ProductIdentity.DisplayName}");
        Width = ContentWidth;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Palette.DialogBrush;
        AppIcon.Apply(this);

        _primary.Click += (_, _) => OnPrimary();
        _notes.Click += (_, _) => Links.Open(_updates.Release?.Url is { Length: > 0 } url ? url : Links.Releases);

        var close = new Button { Content = Loc.T("Close", "关闭"), IsCancel = true, Classes = { Chrome.Theme.DialogButton } };
        close.Click += (_, _) => Close();

        var footer = new Border
        {
            Background = Palette.DialogFooterBrush,
            BorderBrush = Palette.EdgeBrush,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(20, 14),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Children = { close },
            },
        };

        var content = new StackPanel
        {
            Margin = new Thickness(SidePadding, 24, SidePadding, 20),
            Spacing = Palette.GapLarge,
            MaxWidth = ContentWidth - (2 * SidePadding),
            Children = { Identity(), UpdateCard(), Legal() },
        };

        var root = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        root.Children.Add(content);
        Content = root;

        _updates.Changed += Refresh;
        Closed += (_, _) => _updates.Changed -= Refresh;

        KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Escape) Close();
        };

        Refresh();

        // Opening About is asking. The check is skipped only when the user has turned network
        // access off, or when the answer is already on screen.
        Opened += (_, _) =>
        {
            var stale = _updates.State is UpdateState.Idle or UpdateState.UpToDate or UpdateState.NotInstallable
                        || (_updates.State == UpdateState.Failed && _updates.Decision is null);
            if (_updatesEnabled && _automaticChecks() && stale) _ = _updates.CheckAsync();
        };
    }

    /// <summary>The copyright line the assembly was built with, © rather than (c).</summary>
    internal static string Copyright =>
        (typeof(AboutWindow).Assembly.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright
         ?? string.Empty)
        .Replace("(c)", "©", StringComparison.OrdinalIgnoreCase);

    /// <summary>Mark, name, version.</summary>
    private static Control Identity()
    {
        var mark = new Image
        {
            Source = AppIcon.Bitmap,
            Width = 64,
            Height = 64,
            VerticalAlignment = VerticalAlignment.Top,
        };

        var text = new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock
                {
                    Text = ProductIdentity.DisplayName,
                    FontSize = Palette.SubtitleSize,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = Palette.TextBrush,
                    LineHeight = 26,
                },
                new SelectableTextBlock
                {
                    Text = Loc.T($"Version {UpdateService.Current} (64-bit)",
                        $"版本 {UpdateService.Current}（64 位）"),
                    Foreground = Palette.TextBrush,
                },
                new TextBlock
                {
                    Text = Loc.T("A window multiplexer for Windows.", "面向 Windows 的窗口复用器。"),
                    Foreground = Palette.MutedTextBrush,
                    TextWrapping = TextWrapping.Wrap,
                },
            },
        };

        var row = new DockPanel();
        DockPanel.SetDock(mark, Dock.Left);
        mark.Margin = new Thickness(0, 0, Palette.GapLarge, 0);
        row.Children.Add(mark);
        row.Children.Add(text);
        return row;
    }

    /// <summary>Where the update stands, and the one button that moves it on.</summary>
    private Control UpdateCard()
    {
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = Palette.GapSmall,
            Children = { _primary, _notes },
        };

        return new Border
        {
            Background = Palette.SurfaceBrush,
            BorderBrush = Palette.EdgeBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = Palette.SurfaceRadius,
            Padding = new Thickness(16, 14),
            Child = new StackPanel
            {
                Spacing = Palette.GapSmall,
                Children = { _status, _detail, _progress, actions },
            },
        };
    }

    /// <summary>Copyright, licence, notices, and where the project lives.</summary>
    private Control Legal()
    {
        var licence = LinkButton(Loc.T("MIT licence", "MIT 许可证"),
            () => ShowFile("LICENSE", Loc.T("WinMux licence", "WinMux 许可证"), Links.Licence));
        var notices = LinkButton(Loc.T("Third-party notices", "第三方声明"), () =>
            ShowFile("THIRD-PARTY-NOTICES.txt", Loc.T("Third-party notices", "第三方声明"), Links.Repo));

        var links = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                LinkButton(Loc.T("Documentation", "文档"), () => Links.Open(Links.Documentation)),
                LinkButton(Loc.T("Release notes", "发行说明"), () => Links.Open(Links.Releases)),
                LinkButton(Loc.T("Source code", "源代码"), () => Links.Open(Links.Source)),
                LinkButton(Loc.T("Report an issue", "报告问题"), () => Links.Open(Links.Issues)),
            },
        };

        var date = ProductIdentity.GetMetadata("ReleaseDate");
        var maintainer = ProductIdentity.GetMetadata("Maintainer");
        return new StackPanel
        {
            Spacing = 4,
            Children =
            {
                new SelectableTextBlock { Text = Copyright, Foreground = Palette.MutedTextBrush, TextWrapping = TextWrapping.Wrap },
                new TextBlock
                {
                    Text = Loc.T("Upstream authors: ", "上游作者：") + ProductIdentity.GetMetadata("Authors"),
                    Foreground = Palette.MutedTextBrush,
                    TextWrapping = TextWrapping.Wrap,
                },
                new TextBlock
                {
                    IsVisible = !string.IsNullOrWhiteSpace(maintainer),
                    Text = Loc.T("Fork maintainer: ", "二次开发与维护：") + maintainer,
                    Foreground = Palette.MutedTextBrush,
                    TextWrapping = TextWrapping.Wrap,
                },
                new TextBlock
                {
                    IsVisible = !string.IsNullOrWhiteSpace(date),
                    Text = Loc.T($"Release date: {date}", $"发布日期：{date}"),
                    Foreground = Palette.MutedTextBrush,
                },
                new TextBlock
                {
                    Text = Loc.T(ProductIdentity.GetMetadata("AboutDescription"), ProductIdentity.GetMetadata("AboutDescriptionZh")),
                    Foreground = Palette.MutedTextBrush,
                    TextWrapping = TextWrapping.Wrap,
                },
                new TextBlock
                {
                    Text = Loc.T("WinMux is free software under the MIT licence, and ships with open-source " +
                                 "components under their own licences.",
                        "WinMux 是 MIT 许可证下的自由软件，并随附以其自身许可证发布的开源组件。"),
                    Foreground = Palette.MutedTextBrush,
                    TextWrapping = TextWrapping.Wrap,
                    LineHeight = 19,
                },
                new WrapPanel { Children = { licence, notices } },
                links,
            },
        };
    }

    private static Button LinkButton(string text, Action click)
    {
        var button = new HyperlinkButton { Content = text, Padding = new Thickness(0, 2, 16, 2) };
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>
    /// Show a text file that ships beside WinMux.exe, in a window. Opening it with the shell would
    /// hand an extension-less LICENSE to the "How do you want to open this?" dialog.
    /// </summary>
    private void ShowFile(string fileName, string title, string fallbackUrl)
    {
        var path = Path.Combine(AppContext.BaseDirectory, fileName);
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A development build has neither file; the repository does.
            Links.Open(fallbackUrl);
            return;
        }

        new TextFileWindow(title, text).Show(this);
    }

    private void OnPrimary()
    {
        if (!_updatesEnabled) return;

        switch (_updates.State)
        {
            case UpdateState.Available:
                _ = _updates.DownloadAsync();
                break;
            case UpdateState.ReadyToRestart:
                _restart();
                break;
            case UpdateState.Failed:
                _ = _updates.RetryAsync();
                break;
            default:
                _ = _updates.CheckAsync();
                break;
        }
    }

    /// <summary>Redraw from the controller. Every state says what is true and what to do next.</summary>
    private void Refresh()
    {
        // A build with updates turned off must say that, not show a button whose only outcome would
        // be replacing this build with the upstream release.
        if (!_updatesEnabled)
        {
            _status.Text = Loc.T("This build does not check for updates", "此构建不检查更新");
            _detail.Text = Loc.T(
                "Updates are turned off in this build. It is a customized build, so it does not offer " +
                "the upstream release as an update.",
                "此构建为定制版本，已关闭更新检查，不会把上游发行版当作更新提供。");
            _detail.IsVisible = true;
            _progress.IsVisible = false;
            _primary.Content = null;
            _primary.IsVisible = false;
            _notes.IsVisible = false;
            return;
        }

        var release = _updates.Release;
        var (status, detail, button) = _updates.State switch
        {
            UpdateState.Checking => (
                Loc.T("Checking for updates…", "正在检查更新…"),
                Loc.T("Asking GitHub for the newest release.", "正在向 GitHub 查询最新发行版。"),
                null),

            UpdateState.UpToDate => (
                Loc.T("WinMux is up to date", "WinMux 已是最新版本"),
                Checked() + Channel(),
                Loc.T("Check again", "再次检查")),

            UpdateState.Available when release is not null => (
                Loc.T($"{ProductIdentity.DisplayName} {release.Version} is available", $"{ProductIdentity.DisplayName} {release.Version} 已可用"),
                Loc.T("Downloading checks the release against its published SHA-256 before anything is " +
                      "installed. You will be asked to restart afterwards.",
                    "下载时会先用发行版公布的 SHA-256 校验，然后才会安装。完成后会提示你重启。"),
                Loc.T("Download and install", "下载并安装")),

            UpdateState.NotInstallable when release is not null => (
                Loc.T($"{ProductIdentity.DisplayName} {release.Version} is published, but not for this machine",
                    $"{ProductIdentity.DisplayName} {release.Version} 已发布，但不适用于这台计算机"),
                Loc.T("The release has no 64-bit Windows package. Check the release notes for why.",
                    "该发行版没有 64 位 Windows 包。原因见发行说明。"),
                Loc.T("Check again", "再次检查")),

            UpdateState.Downloading when release is not null => (
                Loc.T($"Downloading {ProductIdentity.DisplayName} {release.Version} — {(int)(_updates.Progress * 100)}%",
                    $"正在下载 {ProductIdentity.DisplayName} {release.Version} — {(int)(_updates.Progress * 100)}%"),
                Loc.T("You can close this window; the download carries on.",
                    "你可以关闭此窗口，下载会继续进行。"),
                null),

            UpdateState.ReadyToRestart when release is not null => (
                Loc.T($"Restart to finish updating to {release.Version}",
                    $"重启以完成更新到 {release.Version}"),
                Loc.T("Your layout is saved and restored. Programs in panes are closed and started again, " +
                      "as after any restart — they are not resumed.",
                    "你的布局会被保存并恢复。窗格中的程序会关闭并重新启动，与任何重启一样——它们不会被恢复。"),
                Loc.T("Restart WinMux", "重启 WinMux")),

            UpdateState.Failed => (
                Loc.T("The update did not complete", "更新未完成"),
                _updates.Error ?? Loc.T("Something went wrong.", "出现了问题。"),
                Loc.T("Try again", "重试")),

            _ => _automaticChecks()
                ? (Loc.T("Checking for updates…", "正在检查更新…"), "", null)
                : (Loc.T("Automatic update checks are off", "自动检查更新已关闭"),
                   Loc.T("WinMux does not go to the network unless you ask. Turn checks back on in Settings → Updates.",
                       "除非你主动要求，WinMux 不会访问网络。可在“设置 → 更新”中重新开启检查。"),
                   Loc.T("Check for updates", "检查更新")),
        };

        _status.Text = status;
        _status.Foreground = _updates.State == UpdateState.Failed ? Palette.DangerBrush : Palette.TextBrush;
        _detail.Text = detail;
        _detail.IsVisible = detail.Length > 0;

        _progress.IsVisible = _updates.State == UpdateState.Downloading;
        _progress.IsIndeterminate = _updates.State == UpdateState.Downloading && _updates.Progress <= 0;
        _progress.Value = _updates.Progress;

        _primary.Content = button;
        _primary.IsVisible = button is not null;
        _notes.IsVisible = release is not null && _updates.State is not UpdateState.UpToDate;
    }

    private string Checked() =>
        _updates.LastChecked is { } at
            ? Loc.T($"Checked at {at:HH:mm}. You have the newest release",
                $"已于 {at:HH:mm} 检查，你使用的是最新版本")
            : Loc.T("You have the newest release", "你使用的是最新版本");

    private static string Channel() =>
        Settings.ShellSettings.Current.UpdateChannel == Core.Update.UpdateChannel.Prerelease
            ? Loc.T(" on the prerelease channel.", "，并位于预发布通道。")
            : Loc.T(".", "。");

    /// <summary>For tests: what the card says.</summary>
    internal string StatusText => _status.Text ?? string.Empty;

    /// <summary>For tests: the button's label, or null when there is none.</summary>
    internal string? PrimaryText => _primary.IsVisible ? _primary.Content as string : null;

    internal void ClickPrimary() => OnPrimary();
}
