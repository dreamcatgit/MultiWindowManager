using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using WinMux.Core.Layout;
using WinMux.Core.Settings;
using WinMux.Core.Update;
using WinMux.Shell.Actions;
using WinMux.Shell.Localization;
using WinMux.Shell.Update;

namespace WinMux.Shell.Chrome;

/// <summary>
/// The window's toolbar: every layout operation as a button, next to the keys that also do it.
///
/// WinMux is a multiplexer, so the tmux-style prefix stays the fast path — but a prefix is
/// something you have to be told about, and an application whose entire interface is undiscoverable
/// keystrokes is a terminal program wearing a window. Each button dispatches the *same named
/// action* as the keymap, the palette and the CLI (CLAUDE.md section 6), so there is one
/// implementation of "split into columns" and four ways to ask for it.
///
/// It lives in its own dock region, never over the canvas: a pane hosting a native window paints
/// above anything the shell draws, and a toolbar drawn over a pane would disappear behind Explorer.
/// </summary>
internal static class ShellToolbar
{
    /// <param name="dispatch">Runs a named action, exactly as a key binding would.</param>
    /// <param name="setTabPlacement">Moves the focused stack's tabs. Not a named action: it needs a target.</param>
    /// <param name="openProfile">Opens one profile in a pane. Split when the second argument is true.</param>
    /// <param name="profiles">The live profile list, read each time a menu opens so it never goes stale.</param>
    public static Control Build(
        Action<string> dispatch,
        Action<TabStripPlacement> setTabPlacement,
        Action<LaunchProfile, bool> openProfile,
        Func<IReadOnlyList<LaunchProfile>> profiles)
    {
        var bar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            // No vertical margin: 32px buttons inside a 40px caption row have 8px of slack, and
            // adding 6 top and bottom made the row 44 and clipped the hover fill at both ends.
            Margin = new Thickness(8, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };

        // The New menu IS the profile list. Adding a profile adds it here, in the palette and in
        // an empty pane's launcher at once, because all three read the same list.
        bar.Children.Add(ProfileButton(dispatch, openProfile, profiles));

        bar.Children.Add(Command(Icons.Folder(),
            Loc.T("Files", "文件"),
            Loc.T("Open the file browser in a new tab", "在新标签中打开文件浏览器"),
            ShellActionNames.NewFileBrowser, dispatch));

        bar.Children.Add(Command(Icons.Terminal(),
            Loc.T("Scripts", "脚本"),
            Loc.T("Open the saved PowerShell script library", "打开已保存的 PowerShell 脚本库"),
            ShellActionNames.ShowScripts, dispatch));
        bar.Children.Add(Command(Icons.Stop(),
            Loc.T("Stop", "停止"),
            Loc.T("Stop the process in the focused pane", "停止当前窗格中运行的进程"),
            ShellActionNames.StopScript, dispatch));
        bar.Children.Add(Command(Icons.Restart(),
            Loc.T("Restart", "重启"),
            Loc.T("Re-run the focused script/terminal in place", "原位重新运行当前脚本或终端"),
            ShellActionNames.RestartScript, dispatch));

        bar.Children.Add(Divider());

        bar.Children.Add(Command(Icons.SplitColumns(),
            Loc.T("Split right", "向右拆分"),
            Loc.T("Split the focused pane into columns", "把当前窗格向右拆分为多列"),
            ShellActionNames.SplitColumns, dispatch));
        bar.Children.Add(Command(Icons.SplitRows(),
            Loc.T("Split down", "向下拆分"),
            Loc.T("Split the focused pane into rows", "把当前窗格向下拆分为多行"),
            ShellActionNames.SplitRows, dispatch));

        bar.Children.Add(Divider());

        bar.Children.Add(SplitButton(
            Icons.TabGroup(),
            Loc.T("Tab group", "标签组"),
            Loc.T("Put the focused pane in a tab group of its own", "把当前窗格放入独立的标签组"),
            () => dispatch(ShellActionNames.NewTabGroup),
            [
                (Loc.T("New tab here", "在此新建标签"), ShellActionNames.NewTab),
                (Loc.T("New tab group", "新建标签组"), ShellActionNames.NewTabGroup),
                (Loc.T("New tab group, tabs down the side", "新建标签组（标签在侧边）"), ShellActionNames.NewTabVertical),
            ],
            dispatch,
            extras:
            [
                (Loc.T("Move tabs to the top", "标签移到顶部"), () => setTabPlacement(TabStripPlacement.Top)),
                (Loc.T("Move tabs to the bottom", "标签移到底部"), () => setTabPlacement(TabStripPlacement.Bottom)),
                (Loc.T("Move tabs to the left", "标签移到左侧"), () => setTabPlacement(TabStripPlacement.Left)),
                (Loc.T("Move tabs to the right", "标签移到右侧"), () => setTabPlacement(TabStripPlacement.Right)),
            ]));

        bar.Children.Add(Divider());

        // Session and settings live in the same row as everything else.
        //
        // They were a separate right-aligned group once, and did not render — not the buttons, not
        // a debug background on the panel itself — while layout reported the group as visible with
        // sensible bounds. That was recorded as an unexplained Avalonia failure. It is now very
        // likely to have been neither Avalonia nor right-alignment: the caption buttons produced
        // the identical symptom later, and the cause was a DPI-unaware screenshot capturing the
        // wrong region of the screen (ADR 0016). Nobody has re-tested the right-aligned group, so
        // these stay in the flow — which is where Windows Terminal keeps its equivalents anyway.
        // The row scrolls when the window is too narrow, so a button can be off-screen but never
        // silently absent.
        bar.Children.Add(SplitButton(
            Icons.Save(), string.Empty,
            Loc.T("Save the session now", "立即保存会话"),
            () => dispatch(ShellActionNames.SaveSession),
            [
                (Loc.T("Open session…", "打开会话…"), ShellActionNames.OpenSession),
                (Loc.T("Save", "保存"), ShellActionNames.SaveSession),
                (Loc.T("Save as…", "另存为…"), ShellActionNames.SaveSessionAs),
            ],
            dispatch));
        bar.Children.Add(IconOnly(Icons.Settings(),
            Loc.T("Settings", "设置"), ShellActionNames.ShowSettings, dispatch));
        bar.Children.Add(IconOnly(Icons.Commands(),
            Loc.T("All commands by name (Ctrl+B then :)", "按名称查找所有命令（Ctrl+B 再按 :）"),
            ShellActionNames.ShowPalette, dispatch));

        var layout = new ScrollViewer
        {
            Content = bar,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        };

        return new Border
        {
            // The caption owns the fill. A translucent second layer here makes only the
            // toolbar column lighter than the caption buttons.
            Background = Brushes.Transparent,
            Child = layout,
        };
    }

    /// <summary>
    /// Help: the documentation, the release notes, and About — which is where updates are, as in
    /// every other desktop application, rather than two loose commands at the bottom of this menu.
    ///
    /// A question mark rather than a hamburger, and a menu rather than a button, because these are
    /// the things a person looks for by category rather than by name — and because anything longer
    /// than a tooltip belongs on the documentation site, not in the application.
    /// </summary>
    internal static Button BuildHelpButton(Action<string> dispatch, UpdateController updates)
    {
        var button = Styled(Icons.Help(), Loc.T("Help", "帮助"));
        button.Classes.Remove(Theme.ToolbarButton);
        button.Classes.Add(Theme.IconButton);

        // This button stays beside the window controls even when root tabs replace the toolbar.
        var badge = new Border
        {
            Width = 7,
            Height = 7,
            CornerRadius = new CornerRadius(4),
            Background = Palette.AccentBrush,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false,
        };
        badge.Classes.Add("update-badge");
        button.Content = new Panel { Children = { Icons.Help(), badge } };
        void RefreshBadge()
        {
            badge.IsVisible = updates.Decision?.Outcome == UpdateOutcome.UpdateAvailable;
            ToolTip.SetTip(button, badge.IsVisible
                ? Loc.T("Update available — Help and About", "有可用更新 — 见帮助与关于")
                : Loc.T("Help and About", "帮助与关于"));
        }
        updates.Changed += RefreshBadge;
        RefreshBadge();

        var menu = new ContextMenu
        {
            ItemsSource = new Control[]
            {
                Leaf(Loc.T("Documentation", "文档"), () => dispatch(ShellActionNames.OpenDocumentation)),
                Leaf(Loc.T("Release notes", "发行说明"), () => Update.Links.Open(Update.Links.Releases)),
                Leaf(Loc.T("Report an issue", "报告问题"), () => Update.Links.Open(Update.Links.Issues)),
                new Separator(),
                Leaf(Loc.T($"About {ProductIdentity.DisplayName}", $"关于 {ProductIdentity.DisplayName}"), () => dispatch(ShellActionNames.ShowAbout)),
                Leaf(Loc.T("Check for updates", "检查更新"), () => dispatch(ShellActionNames.CheckForUpdates)),
            },
        };
        button.ContextMenu = menu;

        button.Click += (_, _) =>
        {
            menu.PlacementTarget = button;
            menu.Open(button);
        };

        return button;
    }

    /// <summary>"New", with every profile behind it and a way to add one.</summary>
    private static Control ProfileButton(
        Action<string> dispatch,
        Action<LaunchProfile, bool> openProfile,
        Func<IReadOnlyList<LaunchProfile>> profiles)
    {
        var main = Styled(
            WithLabel(Icons.Terminal(), Loc.T("New", "新建")),
            Loc.T("Open the default terminal in a new tab", "在新标签中打开默认终端"));
        main.CornerRadius = new CornerRadius(4, 0, 0, 4);
        main.Click += (_, _) => dispatch(ShellActionNames.NewTab);

        var chevron = Styled(Icons.Chevron(), Loc.T("Everything you can open", "所有可打开的内容"));
        chevron.Classes.Remove(Theme.ToolbarButton);
        chevron.Classes.Add(Theme.IconButton);
        chevron.CornerRadius = new CornerRadius(0, 4, 4, 0);
        chevron.Padding = new Thickness(3, 6);

        var menu = new ContextMenu();
        chevron.Click += (_, _) =>
        {
            // Rebuilt on every open rather than cached: a profile added in Settings has to appear
            // without restarting, and this menu is the most likely place someone looks for it.
            var items = new List<Control>();
            var live = profiles();

            foreach (var profile in live.Where(p => p.Kind == ProfileKind.Terminal))
                items.Add(ProfileItem(profile, openProfile));

            var apps = live.Where(p => p.Kind == ProfileKind.Application).ToArray();
            if (apps.Length > 0)
            {
                items.Add(new Separator());
                foreach (var profile in apps) items.Add(ProfileItem(profile, openProfile));
            }

            items.Add(new Separator());
            var empty = new MenuItem { Header = Loc.T("Empty pane", "空窗格") };
            empty.Click += (_, _) => dispatch(ShellActionNames.NewEmptyPane);
            items.Add(empty);

            var saved = new MenuItem
            {
                Header = Loc.T("Saved connections from other tools…", "来自其它工具的已保存连接…"),
            };
            saved.Click += (_, _) => dispatch(ShellActionNames.ShowConnections);
            items.Add(saved);

            var manage = new MenuItem { Header = Loc.T("Add or edit profiles…", "添加或编辑启动配置…") };
            manage.Click += (_, _) => dispatch(ShellActionNames.ShowSettings);
            items.Add(manage);

            menu.ItemsSource = items;
            menu.PlacementTarget = chevron;
            menu.Open(chevron);
        };

        var group = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 0 };
        group.Children.Add(main);
        group.Children.Add(chevron);
        return group;
    }

    private static MenuItem ProfileItem(LaunchProfile profile, Action<LaunchProfile, bool> openProfile)
    {
        var item = new MenuItem { Header = profile.Name };
        item.Click += (_, _) => openProfile(profile, false);

        var split = new MenuItem { Header = Loc.T("Split right with this", "用此项向右拆分") };
        split.Click += (_, _) => openProfile(profile, true);
        item.ItemsSource = new[]
        {
            Leaf(Loc.T("Open in a new tab", "在新标签中打开"), () => openProfile(profile, false)),
            split,
        };
        return item;
    }

    private static MenuItem Leaf(string header, Action invoke)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => invoke();
        return item;
    }

    private static Control Command(Control icon, string label, string tip, string action, Action<string> dispatch)
    {
        var button = Styled(icon, tip);
        button.Classes.Remove(Theme.ToolbarButton);
        button.Classes.Add(Theme.IconButton);
        button.Click += (_, _) => dispatch(action);
        return button;
    }

    private static Control IconOnly(Control icon, string tip, string action, Action<string> dispatch)
    {
        var button = Styled(icon, tip);
        button.Classes.Remove(Theme.ToolbarButton);
        button.Classes.Add(Theme.IconButton);
        button.Click += (_, _) => dispatch(action);
        return button;
    }

    /// <summary>A primary action with a dropdown of variants attached to its right edge.</summary>
    private static Control SplitButton(
        Control icon,
        string label,
        string tip,
        Action primary,
        (string Header, string Action)[] variants,
        Action<string> dispatch,
        (string Header, Action Invoke)[]? extras = null)
    {
        var main = Styled(icon, tip);
        main.Classes.Remove(Theme.ToolbarButton);
        main.Classes.Add(Theme.IconButton);
        main.CornerRadius = new CornerRadius(4, 0, 0, 4);

        var chevron = Styled(Icons.Chevron(), Loc.T("More", "更多"));
        chevron.Classes.Remove(Theme.ToolbarButton);
        chevron.Classes.Add(Theme.IconButton);
        chevron.CornerRadius = new CornerRadius(0, 4, 4, 0);
        chevron.Padding = new Thickness(3, 6);

        main.Click += (_, _) => primary();

        var items = new List<Control>();
        foreach (var (header, action) in variants)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => dispatch(action);
            items.Add(item);
        }
        if (extras is { Length: > 0 })
        {
            items.Add(new Separator());
            foreach (var (header, invoke) in extras)
            {
                var item = new MenuItem { Header = header };
                item.Click += (_, _) => invoke();
                items.Add(item);
            }
        }

        var menu = new ContextMenu { ItemsSource = items };
        chevron.Click += (_, _) => { menu.PlacementTarget = chevron; menu.Open(chevron); };
        chevron.ContextMenu = menu;

        var group = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 0 };
        group.Children.Add(main);
        group.Children.Add(chevron);
        return group;
    }

    private static Control WithLabel(Control icon, string label)
    {
        if (string.IsNullOrEmpty(label)) return icon;

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
        row.Children.Add(icon);
        row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    private static Button Styled(object content, string tip)
    {
        var button = new Button
        {
            Content = content,
            VerticalAlignment = VerticalAlignment.Center,
            [ToolTip.TipProperty] = tip,
        };
        button.Classes.Add(Theme.ToolbarButton);
        return button;
    }

    private static Control Divider() => new Border
    {
        Width = 1,
        Margin = new Thickness(6, 8),
        Background = Palette.EdgeBrush,
    };
}
