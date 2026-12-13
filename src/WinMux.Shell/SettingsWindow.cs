using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using WinMux.Core.Layout;
using WinMux.Core.Settings;
using WinMux.Core.Update;
using WinMux.Shell.Chrome;
using WinMux.Shell.Localization;

namespace WinMux.Shell;

/// <summary>
/// The settings dialog.
///
/// Every control here changes something visible, and nothing is shown that WinMux does not actually
/// honour: a settings page full of inert switches is a worse lie than having no settings page. What
/// cannot be changed yet — where the session lives, which quirks file is loaded, the version — is
/// shown as information, clearly not as a control.
/// </summary>
internal sealed class SettingsWindow : Window
{
    private readonly ComboBox _language;
    private readonly ComboBox _theme;
    private readonly ComboBox _rendering;
    private readonly ListBox _profileList;
    private readonly ComboBox _terminal;
    private readonly List<LaunchProfile> _profiles;
    private string _pendingDefaultTerminal = string.Empty;
    private readonly ComboBox _tabPlacement;
    private readonly CheckBox _confirmClosing;
    private readonly CheckBox _reattachApps;
    private readonly ComboBox _notifications;
    private readonly TextBox _fontFamily;
    private readonly NumericUpDown _fontSize;
    private readonly CheckBox _checkUpdates;
    private readonly ComboBox _updateChannel;

    /// <summary>Null unless the user saved; otherwise the settings they chose.</summary>
    public WinMuxSettings? Result { get; private set; }

    /// <summary>Set when the user asked for the cwd-reporting page on the way out.</summary>
    public bool OpenCwdReporting { get; private set; }

    /// <summary>The edited profile list, when the user saved. Null means they cancelled.</summary>
    public IReadOnlyList<LaunchProfile>? Profiles { get; private set; }

    public SettingsWindow(
        WinMuxSettings current,
        IReadOnlyList<LaunchProfile> profiles,
        string sessionPath,
        string settingsPath,
        string profilesPath)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(profiles);
        _profiles = [.. profiles];

        Title = Loc.T($"{ProductIdentity.DisplayName} settings", $"{ProductIdentity.DisplayName} 设置");

        // Sized and resizable rather than shrink-wrapped and fixed. The page is about 2,100px of
        // cards; at the old fixed 640px viewport that was three and a third screens of scrolling
        // with no way to make the window taller, on any monitor. The height is clamped to the
        // screen once there is a screen to ask (see Opened).
        Width = 660;
        Height = 820;
        MinWidth = 560;
        MinHeight = 420;
        CanResize = true;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Palette.DialogBrush;
        Chrome.AppIcon.Apply(this);

        // Language names stay in their own language: someone who needs English has to be able to
        // find it while the interface is in Chinese, and vice versa.
        _language = Choice(
            [("简体中文", UiLanguage.SimplifiedChinese), ("English", UiLanguage.English)],
            current.Language);
        _language.Name = "LanguagePreference";

        _theme = Choice(
            [
                (Loc.T("Follow Windows", "跟随 Windows"), ThemePreference.System),
                (Loc.T("Dark", "深色"), ThemePreference.Dark),
                (Loc.T("Light", "浅色"), ThemePreference.Light),
            ],
            current.Theme);

        _rendering = Choice(
            [
                (Loc.T("Automatic (GPU with software fallback)", "自动（优先 GPU，失败时用软件）"), RenderingPreference.Automatic),
                (Loc.T("Software", "软件"), RenderingPreference.Software),
            ], current.Rendering);
        _rendering.Name = "RenderingPreference";

        // The default-terminal list IS the profile list, so "which terminals do I have" and
        // "which one opens by default" stop being two unrelated ideas.
        _terminal = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            CornerRadius = Palette.ControlRadius,
        };

        // No fixed height: 210px cut the fourth profile through the middle of its name, which reads
        // as a rendering fault rather than as "there is more below". It now takes what it needs and
        // scrolls only once there are more profiles than fit.
        _profileList = new ListBox
        {
            MinHeight = 120,
            MaxHeight = 320,
            CornerRadius = Palette.ControlRadius,
            Background = Palette.SurfaceBrush,
        };
        _profileList.DoubleTapped += (_, _) => _ = EditSelectedAsync();

        _tabPlacement = Choice(
            [
                (Loc.T("Top", "顶部"), TabStripPlacement.Top),
                (Loc.T("Bottom", "底部"), TabStripPlacement.Bottom),
                (Loc.T("Left", "左侧"), TabStripPlacement.Left),
                (Loc.T("Right", "右侧"), TabStripPlacement.Right),
            ],
            current.DefaultTabPlacement);

        _fontFamily = new TextBox
        {
            Text = current.TerminalFontFamily,
            MinWidth = 260,
            PlaceholderText = TerminalFontMetrics.DefaultFontFamily,
        };

        _fontSize = new NumericUpDown
        {
            Value = (decimal)current.TerminalFontSize,
            Minimum = 6,
            Maximum = 72,
            Increment = 1,
            FormatString = "0.#",
            MinWidth = 110,
        };

        _checkUpdates = new CheckBox
        {
            IsChecked = current.CheckForUpdates,
            Foreground = Palette.TextBrush,
            MinWidth = 0,
        };

        _updateChannel = Choice(
            [
                (Loc.T("Stable only", "仅稳定版"), UpdateChannel.Stable),
                (Loc.T("Stable and prereleases", "稳定版与预发布版"), UpdateChannel.Prerelease),
            ],
            current.UpdateChannel);

        // The card supplies the label, so the box itself is only the switch.
        _confirmClosing = new CheckBox
        {
            IsChecked = current.ConfirmBeforeClosingPanes,
            Foreground = Palette.TextBrush,
            MinWidth = 0,
        };

        _reattachApps = new CheckBox
        {
            IsChecked = current.ReattachSurvivingApps,
            Foreground = Palette.TextBrush,
            MinWidth = 0,
        };

        _notifications = Choice(
            [
                (Loc.T("Messages and bells", "消息与响铃"), TerminalNotificationPolicy.MessagesAndBells),
                (Loc.T("Messages only", "仅消息"), TerminalNotificationPolicy.Messages),
                (Loc.T("Off", "关闭"), TerminalNotificationPolicy.Off),
            ],
            current.TerminalNotifications);

        var claude = new Button { Content = Loc.T("Set up…", "设置…"), Classes = { Chrome.Theme.DialogButton } };
        claude.Click += (_, _) => _ = SetUpClaudeCodeAsync();

        var cwd = new Button { Content = Loc.T("Set up…", "设置…"), Classes = { Chrome.Theme.DialogButton } };
        cwd.Click += (_, _) => { OpenCwdReporting = true; Close(); };

        var body = new StackPanel { Margin = new Thickness(24, 4, 24, 24), Spacing = Palette.GapSmall };

        // First card on the page: a reader who cannot read the interface has to find this before
        // anything else, and both options are named in their own language so it stays findable
        // from either side.
        body.Children.Add(SettingsCard.Heading(Loc.T("Language", "语言")));
        body.Children.Add(SettingsCard.Row(
            Loc.T("Interface language", "界面语言"),
            _language,
            Loc.T(
                "Simplified Chinese is the default. Windows opened after saving follow the choice; " +
                "restart WinMux to apply it to the whole interface.",
                "默认使用简体中文。保存后新打开的窗口会使用所选语言；整个界面需重启 WinMux 后生效。")));

        body.Children.Add(SettingsCard.Heading(Loc.T("Appearance", "外观")));
        body.Children.Add(SettingsCard.Row(
            Loc.T("Theme", "主题"),
            _theme,
            Loc.T(
                "Follow Windows to switch with the system light and dark setting.",
                "选择“跟随 Windows”即随系统的浅色/深色设置自动切换。")));
        body.Children.Add(SettingsCard.Row(
            Loc.T("Rendering", "渲染"),
            _rendering,
            Loc.T(
                "Automatic uses GPU drawing when available. Choose Software for VMs or graphics-driver " +
                "problems. Applies to the interface and terminal panes after restarting WinMux.",
                "“自动”在可用时使用 GPU 绘制；虚拟机或显卡驱动异常时可选“软件”。" +
                "重启 WinMux 后对界面与终端窗格生效。")));

        body.Children.Add(SettingsCard.Heading(Loc.T("Profiles", "启动配置")));
        body.Children.Add(SettingsCard.Stacked(
            Loc.T("Everything you can open in a pane", "可在窗格中打开的所有内容"),
            ProfileEditor(),
            Loc.T(
                "Shells and applications alike. These appear in the New menu, in an empty pane's " +
                "launcher and in the command palette.",
                "Shell 与应用程序都算。它们会出现在“新建”菜单、空窗格的启动器以及命令面板中。")));

        body.Children.Add(SettingsCard.Heading(Loc.T("Terminal", "终端")));
        body.Children.Add(SettingsCard.Row(
            Loc.T("Font", "字体"),
            _fontFamily,
            Loc.T(
                "A fallback list. The first font present is used, and the cell size is measured from " +
                "whichever that turns out to be.",
                "回退列表：使用第一个可用的字体，并按该字体测量单元格大小。")));
        body.Children.Add(SettingsCard.Row(
            Loc.T("Font size", "字号"),
            _fontSize,
            Loc.T("In pixels, between 6 and 72.", "以像素为单位，介于 6 与 72 之间。")));

        body.Children.Add(SettingsCard.Row(
            Loc.T("Notifications", "通知"),
            _notifications,
            Loc.T(
                "When a program asks for your attention in a pane you are not looking at — Claude Code " +
                "waiting on a permission, a build that finished — show a Windows notification. Click it to " +
                "go to the pane.",
                "当某个程序在你没有查看的窗格中请求注意时（例如 Claude Code 等待授权、构建完成），" +
                "显示 Windows 通知。点击通知可跳转到该窗格。")));
        if (PlatformServices.Notifications.BlockedReason is { } blocked)
        {
            body.Children.Add(SettingsCard.Warning(
                blocked, Loc.T("Open Windows settings", "打开 Windows 设置"),
                PlatformServices.Notifications.OpenSystemSettings));
        }

        body.Children.Add(SettingsCard.Row(
            Loc.T("Claude Code notifications", "Claude Code 通知"),
            claude,
            Loc.T(
                "Claude Code only notifies terminals it recognises, and WinMux is not one of them. This " +
                "tells it to send its notifications in a form WinMux understands.",
                "Claude Code 只向它认识的终端发送通知，WinMux 不在其中。" +
                "此操作会让它以 WinMux 能理解的形式发送通知。")));

        body.Children.Add(SettingsCard.Heading(Loc.T("New panes", "新建窗格")));
        body.Children.Add(SettingsCard.Row(
            Loc.T("Default terminal", "默认终端"),
            _terminal,
            Loc.T(
                "What a new terminal pane opens, and what the prefix key's split commands use.",
                "新建终端窗格时打开的程序，也是前缀键拆分命令使用的程序。")));
        body.Children.Add(SettingsCard.Row(
            Loc.T("Tabs in a new group", "新分组的标签位置"),
            _tabPlacement,
            Loc.T(
                "Which edge a stack's tab strip takes when you first tab a pane.",
                "首次把窗格放入标签组时，标签栏停靠在哪一边。")));

        body.Children.Add(SettingsCard.Heading(Loc.T("Sessions", "会话")));
        body.Children.Add(SettingsCard.Row(
            Loc.T("Confirm before closing running panes", "关闭正在运行的窗格前确认"),
            _confirmClosing,
            Loc.T(
                "Asks first when an action would close a pane with a program still in it.",
                "当操作将关闭仍有程序在运行的窗格时，先询问。")));
        body.Children.Add(SettingsCard.Row(
            Loc.T("Reattach surviving applications", "重新挂接仍在运行的应用程序"),
            _reattachApps,
            Loc.T(
                "On restart, reuse a detached application window only when its saved identity still matches. " +
                "When off, the pane waits for you to launch a new copy.",
                "重启时，仅当保存的身份仍然匹配才复用已分离的应用窗口。" +
                "关闭时，窗格会等待你手动启动新的副本。")));
        body.Children.Add(SettingsCard.File(
            Loc.T("Session file", "会话文件"), sessionPath, () => OpenFolderOf(sessionPath)));
        body.Children.Add(SettingsCard.File(
            Loc.T("Settings file", "设置文件"), settingsPath, () => OpenFolderOf(settingsPath)));
        body.Children.Add(SettingsCard.File(
            Loc.T("Profiles file", "配置文件"), profilesPath, () => OpenFolderOf(profilesPath)));

        body.Children.Add(SettingsCard.Heading(Loc.T("Working directories", "工作目录")));
        body.Children.Add(SettingsCard.Row(
            Loc.T("Shell directory reporting", "Shell 目录上报"),
            cwd,
            Loc.T(
                "Restoring a pane's directory needs the shell to report it. Without the profile " +
                "snippets, a PowerShell pane restores to the wrong directory as soon as you cd.",
                "恢复窗格的目录需要 shell 主动上报。缺少配置片段时，PowerShell 窗格一旦 cd 就会恢复到错误的目录。")));

        // Hidden rather than disabled: a build that never checks for updates has nothing to configure
        // here, and an inert toggle would read as a bug.
        if (Update.UpdateService.Enabled)
        {
            body.Children.Add(SettingsCard.Heading(Loc.T("Updates", "更新")));
            body.Children.Add(SettingsCard.Row(
                Loc.T("Check for updates on start", "启动时检查更新"),
                _checkUpdates,
                Loc.T(
                    "Looks for a newer release on GitHub. Nothing is ever downloaded or installed without asking.",
                    "在 GitHub 上查找新版本。未经询问不会下载或安装任何内容。")));
            body.Children.Add(SettingsCard.Row(
                Loc.T("Releases to offer", "提供的版本"),
                _updateChannel,
                Loc.T(
                    "Prereleases are tagged builds that have not been declared stable.",
                    "预发布版是尚未宣布为稳定版的构建。")));
        }

        body.Children.Add(SettingsCard.Heading(Loc.T("About", "关于")));
        body.Children.Add(SettingsCard.Info(
            Loc.T("Version", "版本"),
            // The product version, suffix included; the assembly version drops "-test.8".
            Update.UpdateService.Current.ToString()));

        var save = new Button { Content = Loc.T("Save", "保存"), IsDefault = true, Classes = { Chrome.Theme.DialogButton } };
        save.Click += (_, _) =>
        {
            Profiles = _profiles;
            Result = current with
            {
                Language = Selected<UiLanguage>(_language),
                Theme = Selected<ThemePreference>(_theme),
                Rendering = Selected<RenderingPreference>(_rendering),
                DefaultTerminal = SelectedTerminalId(),
                DefaultTabPlacement = Selected<TabStripPlacement>(_tabPlacement),
                ConfirmBeforeClosingPanes = _confirmClosing.IsChecked == true,
                ReattachSurvivingApps = _reattachApps.IsChecked == true,
                TerminalFontFamily = string.IsNullOrWhiteSpace(_fontFamily.Text)
                    ? TerminalFontMetrics.DefaultFontFamily
                    : _fontFamily.Text.Trim(),
                TerminalFontSize = (double)(_fontSize.Value ?? (decimal)TerminalFontMetrics.DefaultFontSize),
                CheckForUpdates = _checkUpdates.IsChecked == true,
                UpdateChannel = Selected<UpdateChannel>(_updateChannel),
                TerminalNotifications = Selected<TerminalNotificationPolicy>(_notifications),
            };
            Close();
        };

        var cancel = new Button { Content = Loc.T("Cancel", "取消"), IsCancel = true, Classes = { Chrome.Theme.DialogButton } };
        cancel.Click += (_, _) => Close();

        var footer = new Border
        {
            Background = Palette.DialogFooterBrush,
            BorderBrush = Palette.EdgeBrush,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(Palette.GapLarge, Palette.GapMedium),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = Palette.GapSmall,
                HorizontalAlignment = HorizontalAlignment.Right,
                Children = { cancel, save },
            },
        };

        var root = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        root.Children.Add(new ScrollViewer { Content = body });
        Content = root;

        // A default of 820 is right on a 1440p display and taller than the whole screen on a
        // 1366x768 laptop. The screen is only knowable once the window has one.
        Opened += (_, _) =>
        {
            if (Screens.ScreenFromWindow(this) is not { } screen) return;
            var available = screen.WorkingArea.Height / screen.Scaling;
            Height = Math.Clamp(Height, MinHeight, Math.Max(MinHeight, available - 80));
        };

        KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Escape) Close();
        };

        _pendingDefaultTerminal = current.DefaultTerminal;
        RenderProfiles();
    }

    /// <summary>The list, and beneath it: add from the catalogue, add by hand, edit, or remove.</summary>
    private Control ProfileEditor()
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = Palette.GapSmall,
        };

        row.Children.Add(Small(Loc.T("Add application…", "添加应用程序…"), () => _ = AddFromCatalogAsync()));

        // Connections had no button of their own. They were reachable — "Add manually…", then a kind
        // dropdown — but nothing on this page said the word, so the only way to discover that WinMux
        // does Remote Desktop at all was to open a dialog named after something else and read a list.
        // CLAUDE.md section 5a: a capability nobody can find is a note to the author.
        row.Children.Add(Small(Loc.T("Add connection…", "添加连接…"), () => _ = AddConnectionAsync()));

        row.Children.Add(Small(Loc.T("Add manually…", "手动添加…"), () => _ = AddManuallyAsync()));
        row.Children.Add(Small(Loc.T("Edit…", "编辑…"), () => _ = EditSelectedAsync()));

        // Remove sits apart from the other four, and reddens under the pointer. It was the fifth
        // identical button in a row of five, one pixel from Edit, and it is the only one of them
        // that destroys something.
        var remove = Small(Loc.T("Remove", "删除"), RemoveSelected);
        remove.Classes.Add(Chrome.Theme.DangerButton);

        var buttons = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Margin = new Thickness(0, Palette.GapMedium, 0, 0),
        };
        Grid.SetColumn(row, 0);
        Grid.SetColumn(remove, 2);
        buttons.Children.Add(row);
        buttons.Children.Add(remove);

        return new StackPanel { Children = { _profileList, buttons } };
    }

    /// <summary>
    /// Show the folder a settings file lives in. The reason to look at one of these paths is nearly
    /// always to go there, and reading it out of a dialog into Explorer by hand is the step this
    /// removes. <c>UseShellExecute</c> hands the path to the shell, which is what opens a window on
    /// it rather than trying to run it.
    /// </summary>
    private static void OpenFolderOf(string path)
    {
        try
        {
            var folder = Path.GetDirectoryName(Path.GetFullPath(path));
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
            using var _ = System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException
                                      or IOException or ArgumentException or NotSupportedException)
        {
            // Nothing here is worth interrupting the dialog for.
        }
    }

    private Button Small(string label, Action invoke)
    {
        var button = new Button
        {
            Content = label,
            MinHeight = Palette.ControlHeight,
            Padding = Palette.ButtonPadding,
            CornerRadius = Palette.ControlRadius,
        };
        button.Click += (_, _) => invoke();
        return button;
    }

    private async Task AddFromCatalogAsync()
    {
        var picker = new AppPickerWindow(PlatformServices.Apps, PlatformServices.AppIcons);
        await picker.ShowDialog(this);
        if (picker.Result is not { } app) return;

        // Straight into the editor rather than straight into the list: the catalogue supplies a
        // name and a path, and the window rules are exactly what a user may still need to set.
        await EditAsync(new LaunchProfile
        {
            Id = LaunchProfile.MakeId(app.Name),
            Name = app.Name,
            Kind = ProfileKind.Application,
            Program = app.Program,
            Args = app.Arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries),
            WorkingDirectory = app.WorkingDirectory,
            Source = app.Source,
        }, replacing: null);
    }

    private Task AddManuallyAsync() => EditAsync(
        new LaunchProfile { Id = string.Empty, Name = string.Empty, Program = string.Empty },
        replacing: null);

    /// <summary>
    /// The same editor, opened already on a connection so the fields that matter are the ones
    /// showing. SSH is the default because it is the one people reach for most; the kind dropdown
    /// switches to Remote Desktop, SFTP or FTP without leaving the dialog.
    /// </summary>
    private Task AddConnectionAsync() => EditAsync(
        new LaunchProfile
        {
            Id = string.Empty,
            Name = string.Empty,
            Program = string.Empty,
            Kind = ProfileKind.Ssh,
        },
        replacing: null);

    private Task EditSelectedAsync() =>
        Selected() is { } existing ? EditAsync(existing, existing) : Task.CompletedTask;

    private async Task EditAsync(LaunchProfile profile, LaunchProfile? replacing)
    {
        var editor = new ProfileEditorWindow(profile);
        await editor.ShowDialog(this);
        if (editor.Result is not { } edited) return;

        if (replacing is null)
        {
            var id = edited.Id;
            var suffix = 2;
            while (_profiles.Any(p => p.Id == id)) id = $"{edited.Id}-{suffix++}";
            _profiles.Add(edited with { Id = id });
        }
        else
        {
            _profiles[_profiles.IndexOf(replacing)] = edited;
        }

        RenderProfiles();
    }

    private void RemoveSelected()
    {
        if (Selected() is not { } profile) return;
        // Never leave the launcher with nothing to offer.
        if (_profiles.Count == 1) return;
        _profiles.Remove(profile);
        RenderProfiles();
    }

    private LaunchProfile? Selected() => (_profileList.SelectedItem as ListBoxItem)?.Tag as LaunchProfile;

    private void RenderProfiles()
    {
        var selectedId = Selected()?.Id;

        _profileList.ItemsSource = _profiles.Select(profile => new ListBoxItem
        {
            Tag = profile,
            Content = new StackPanel
            {
                Margin = new Thickness(2),
                Children =
                {
                    new TextBlock
                    {
                        Text = profile.Name + (profile.Kind == ProfileKind.Application
                            ? Loc.T("   (application)", "   （应用程序）")
                            : ""),
                        Foreground = Palette.TextBrush,
                    },
                    new TextBlock
                    {
                        Text = profile.Program + (profile.Args.Count > 0 ? " " + string.Join(" ", profile.Args) : ""),
                        FontSize = Palette.CaptionSize,
                        Foreground = Palette.FaintTextBrush,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    },
                },
            },
        }).ToArray();

        var index = _profiles.FindIndex(p => p.Id == selectedId);
        _profileList.SelectedIndex = index >= 0 ? index : (_profiles.Count > 0 ? 0 : -1);

        // The default-terminal choice can only offer terminals, and has to survive one being
        // renamed, added or deleted while this dialog is open.
        var currentTerminal = SelectedTerminalId();
        var terminals = _profiles.Where(p => p.Kind == ProfileKind.Terminal).ToArray();
        _terminal.ItemsSource = terminals
            .Select(p => new ComboBoxItem { Content = p.Name, Tag = p.Id })
            .ToArray();
        var terminalIndex = Array.FindIndex(terminals, p => p.Id == currentTerminal);
        _terminal.SelectedIndex = terminals.Length == 0 ? -1 : Math.Max(0, terminalIndex);
        _pendingDefaultTerminal = currentTerminal;
    }

    private string SelectedTerminalId() =>
        (_terminal.SelectedItem as ComboBoxItem)?.Tag as string ?? _pendingDefaultTerminal;

    /// <summary>
    /// Point Claude Code's notifications at WinMux. It is another program's configuration file, so
    /// this says exactly what will change and where before touching it, and touches one key.
    /// </summary>
    private async Task SetUpClaudeCodeAsync()
    {
        var state = ClaudeCodeNotifications.Inspect(ClaudeCodeNotifications.DefaultPath());

        var title = Loc.T("Claude Code notifications", "Claude Code 通知");
        if (state.Problem is not null)
        {
            var instruction = Loc.T(state.Problem,
                $"无法读取 JSON 配置文件 {state.Path}。如需手动设置，请添加 \"{ClaudeCodeNotifications.Key}\": \"{ClaudeCodeNotifications.Channel}\"。"
                + (state.ProblemDetail is { } detail ? $"\n\n详细信息：{detail}" : string.Empty));
            await new NoticeWindow(title, instruction).ShowDialog(this);
            return;
        }

        if (state.IsSetUp)
        {
            await new NoticeWindow(
                title,
                Loc.T($"Claude Code is already set to send notifications WinMux can show " +
                    $"({ClaudeCodeNotifications.Key} is \"{state.Current}\" in {state.Path}).",
                    $"Claude Code 已配置为发送 WinMux 可显示的通知。配置文件 {state.Path} 中的 {ClaudeCodeNotifications.Key} 为 \"{state.Current}\"。"))
                .ShowDialog(this);
            return;
        }

        var confirmed = await NoticeWindow.ConfirmAsync(
            this,
            Loc.T("Send Claude Code's notifications to WinMux", "将 Claude Code 通知发送到 WinMux"),
            Loc.T($"Claude Code only sends desktop notifications to terminals it recognises. WinMux will set " +
            $"{ClaudeCodeNotifications.Key} to \"{ClaudeCodeNotifications.Channel}\" in\n\n{state.Path}\n\n" +
            (state.Current is null ? "It is not set at the moment. " : $"It is \"{state.Current}\" at the moment. ") +
            (state.Exists ? "Every other setting is kept, and the current file is saved beside it as a backup. " : "") +
            "Claude Code sessions already running pick it up when they are restarted.",
                $"Claude Code 只会向它识别的终端发送桌面通知。WinMux 会在以下文件中将 {ClaudeCodeNotifications.Key} " +
                $"设为 \"{ClaudeCodeNotifications.Channel}\"：\n\n{state.Path}\n\n" +
                (state.Current is null ? "目前尚未设置。 " : $"当前值为 \"{state.Current}\"。 ") +
                (state.Exists ? "其他设置会保留，原文件会在同一目录备份。 " : "") +
                "正在运行的 Claude Code 会话在重启后使用新设置。"),
            Loc.T("Set it", "应用设置"));
        if (!confirmed) return;

        try
        {
            ClaudeCodeNotifications.Apply(state.Path);
            await new NoticeWindow(
                title,
                Loc.T("Done. When Claude Code needs you in a pane you are not looking at, WinMux will show a " +
                    "Windows notification; click it to go straight to that pane.",
                    "设置完成。其他窗格中的 Claude Code 需要你操作时，WinMux 会显示 Windows 通知。点击通知即可切换到对应窗格。"))
                .ShowDialog(this);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            await new NoticeWindow(title, Loc.T($"The file was not changed. {ex.Message}",
                $"配置文件未修改。{ex.Message}")).ShowDialog(this);
        }
    }

    private static ComboBox Choice<T>((string Label, T Value)[] options, T current)
    {
        var box = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            CornerRadius = Palette.ControlRadius,
            ItemsSource = options.Select(option => new ComboBoxItem
            {
                Content = option.Label,
                Tag = option.Value,
            }).ToArray(),
        };

        // Select what is in force, rather than assuming the first entry is the default: a settings
        // dialog that opens showing the wrong value is how people change things by accident.
        box.SelectedIndex = Math.Max(0, Array.FindIndex(options, option => Equals(option.Value, current)));
        return box;
    }

    private static T Selected<T>(ComboBox box) => (T)((ComboBoxItem)box.SelectedItem!).Tag!;
}
