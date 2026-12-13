using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WinMux.Core.Layout;
using WinMux.Core.Model;
using WinMux.Core.Session;
using WinMux.Core.Scripts;
using WinMux.Shell.Update;
using WinMux.Core.Update;
using WinMux.Panes;
using WinMux.Shell.Actions;
using WinMux.Shell.Chrome;
using WinMux.Shell.Cwd;
using WinMux.Shell.FileBrowser;
using WinMux.Shell.Keymap;
using WinMux.Shell.Panes;
using WinMux.Shell.Scripts;
using WinMux.Platform;
using Avalonia.Platform.Storage;
using CoreRect = WinMux.Core.Layout.Rect;

namespace WinMux.Shell;

/// <summary>
/// The shell window: one OS window holding the layout tree.
///
/// Terminal panes are Avalonia controls. Each foreign app is embedded by a separate PaneHost
/// process whose top-level window follows its pane rectangle. The shell never reparents a pane
/// host and never calls a foreign application's HWND; see ADR 0001.
/// </summary>
internal sealed partial class MainWindow : Window
{
    private readonly Canvas _canvas = new();

    /// <summary>
    /// The per-stack tab strips currently on screen, rebuilt from the arrangement each layout.
    /// There is one per stack, drawn where that stack is — see <see cref="TabStripView"/>.
    /// </summary>
    private readonly List<Control> _tabStrips = [];
    private Control _captionToolbar = null!;
    private ContentControl _captionTabsHost = null!;
    private Control? _captionTabView;
    private readonly Dictionary<PaneId, Border> _paneHeaders = [];

    /// <summary>
    /// The visible handle in each divider gutter, rebuilt with the strips on every layout.
    ///
    /// The gutters were always draggable and always invisible: six pixels of window background
    /// with no handle and no cursor change, so nothing said a pane could be resized at all.
    /// </summary>
    private readonly List<Control> _dividerHandles = [];

    /// <summary>
    /// The ring around the focused pane, or null when nothing is focused.
    ///
    /// It lives here rather than inside the pane because it has to be drawn *in the gutter*: a pane
    /// hosting a native window paints over anything Avalonia draws inside that pane's rectangle
    /// (CLAUDE.md section 6), so a border drawn by the pane would be invisible for exactly the
    /// panes hardest to identify. Inflating into the divider gap keeps every pixel of it outside
    /// every pane.
    ///
    /// It also replaces a ring the terminal drew only when <c>IsKeyboardFocusWithin</c> — which is
    /// false whenever a dialog, the palette or a foreign pane has focus, so the mark vanished in
    /// precisely the situations where "which pane does this act on?" is worth asking.
    /// </summary>
    private Control? _focusRing;
    /// <summary>The focused pane and its captured working directory.</summary>
    private readonly TextBlock _statusLocation = new()
    {
        FontSize = Palette.CaptionSize,
        Foreground = Palette.MutedTextBrush,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    /// <summary>The session file and whether it is saved.</summary>
    private readonly TextBlock _statusSession = new()
    {
        FontSize = Palette.CaptionSize,
        Foreground = Palette.FaintTextBrush,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
        Margin = new Thickness(Palette.GapLarge, 0),
    };

    /// <summary>The prefix, as a chip that lights up while the prefix is armed.</summary>
    private readonly TextBlock _statusPrefix = new()
    {
        FontSize = Palette.CaptionSize,
        Foreground = Palette.MutedTextBrush,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
    };

    private Border _statusPrefixChip = null!;

    /// <summary>The last thing that happened, which clears itself rather than lingering all session.</summary>
    private readonly TextBlock _statusMessage = new()
    {
        FontSize = Palette.CaptionSize,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
        IsVisible = false,
    };

    private readonly DispatcherTimer _messageTimer = new() { Interval = TimeSpan.FromSeconds(8) };
    private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private StatusMessageKind _messageKind = StatusMessageKind.Info;
    private readonly Dictionary<PaneId, IPaneRuntime> _runtimes = [];
    private readonly PaneProviderRegistry _providers;
    private readonly ForeignAppPaneProvider _foreignProvider;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly ActionDispatcher _actions = new();
    private readonly KeyBindingTable _bindings;
    private readonly KeymapRouter _keymap;

    /// <summary>
    /// The one command palette, or null when none is open.
    ///
    /// Held here rather than created per invocation because the palette used to be newed up on
    /// every dispatch: pressing the key ten times gave ten palettes, stacked, each with its own
    /// query and its own idea of what was selected.
    /// </summary>
    private CommandPaletteWindow? _palette;
    private IDisposable? _foregroundWatch;

    /// <summary>
    /// The one update, shared by the About window, the startup check and the palette actions, so
    /// that a download started anywhere is seen everywhere.
    /// </summary>
    private readonly UpdateController _updates = new(
        cancellationToken => UpdateService.CheckAsync(Settings.ShellSettings.Current.UpdateChannel, cancellationToken),
        (decision, progress, cancellationToken) => UpdateService.StageAsync(decision, progress, cancellationToken));

    /// <summary>The About window, when it is open. One at a time.</summary>
    private AboutWindow? _about;

    /// <summary>The open-windows tray, when it is up. One, like the palette and the find bar.</summary>
    private WindowPickerWindow? _windowTray;

    /// <summary>The one find bar, for the same reason the palette is one: asking twice means "find".</summary>
    private TerminalSearchWindow? _search;

    /// <summary>Shared across windows; null only in the older unit-test construction path.</summary>
    private readonly ScriptCatalogService? _scripts;

    /// <summary>The script library window, when open. One per window, like the palette.</summary>
    private ScriptsWindow? _scriptsWindow;
    private readonly SessionController _session;
    private readonly DispatcherTimer _cwdCaptureTimer;

    private LayoutTree _tree;
    private WindowHandle _shellHwnd;
    private string _message = "";
    private Divider? _dragDivider;
    private Avalonia.Point _lastDragPoint;
    private bool _shutdownStarted;
    private bool _isActive;

    /// <summary>Closing because an update is waiting to install, which changes what a stuck close should say.</summary>
    private bool _closingForUpdate;
    private bool _shutdownComplete;
    private bool _paneCloseInProgress;
    private readonly TaskCompletionSource _startupReady = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public MainWindow(
        LayoutTree tree,
        SessionController session,
        KeymapConfiguration keymapConfiguration,
        string title,
        ScriptCatalogService? scripts = null)
    {
        _tree = tree;
        _session = session;
        _scripts = scripts;
        _session.Register(this);
        _foreignProvider = new ForeignAppPaneProvider(() => _shellHwnd, PlatformServices.HostWindows);
        _providers = new PaneProviderRegistry([
            new TerminalPaneProvider(),
            new FileBrowserPaneProvider(() => Environment.CurrentDirectory, () => this),
            new EmptyPaneProvider(
                new EmptyPaneCommands(
                    (pane, profile) => Run(ReplacePaneAsync(pane, ProfilePaneFactory.Create(profile,
                        _tree.GetPane(_tree.Focused)?.Restore.Cwd),
                        Localization.Loc.T("opened " + profile.Name, "已打开 " + profile.Name))),
                    pane => Run(ChooseApplicationForAsync(pane)),
                    pane => Run(AttachWindowToAsync(pane)),
                    pane => Run(ReplacePaneAsync(
                        pane,
                        // Inherit the focused pane's directory, so "file browser here" opens where
                        // you already were rather than wherever WinMux happened to start.
                        NewFileBrowserPane(_tree.GetPane(_tree.Focused)?.Restore.Cwd.Path),
                        Localization.Loc.T("opened the file browser", "已打开文件浏览器"))),
                    (pane, kind) => Run(OpenPaneKindInAsync(pane, kind)),
                    (pane, kind) => Run(ConnectInPaneAsync(pane, kind)),
                    pane =>
                    {
                        FocusPane(pane);
                        Run(AddTabGroupAsync(Pane.Empty(), Localization.Loc.T("new tab group", "新建标签组")));
                    },
                    pane => Run(ShowConnectionsAsync(pane))),
                () => Settings.ShellProfiles.All,
                PlatformServices.AppIcons,
                OfferablePaneKinds),
            _foreignProvider,
        ]);
        LoadExternalProviders();
        _cwdCaptureTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _cwdCaptureTimer.Tick += (_, _) =>
        {
            RefreshPaneRestoreStates();
            _session.RequestSave();
        };
        _actions.BackgroundDispatchCompleted += result => Dispatcher.UIThread.Post(() =>
        {
            if (!result.Succeeded) _message = result.Error ?? Localization.Loc.T("action failed", "操作失败");
            UpdateStatus();
        });
        RegisterActions();
        _bindings = new KeyBindingTable(keymapConfiguration);
        _keymap = new KeymapRouter(_bindings, _actions);

        Title = ProductIdentity.WindowTitle(title);
        Chrome.AppIcon.Apply(this);
        Width = tree.Bounds.Width > 0 ? Math.Max(640, tree.Bounds.Width) : 1400;
        Height = tree.Bounds.Height > 0 ? Math.Max(400, tree.Bounds.Height) : 860;
        if (!tree.Bounds.IsEmpty)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = new PixelPoint(tree.Bounds.X, tree.Bounds.Y);
        }
        // Mica: the Windows 11 backdrop, the desktop wallpaper blurred and tinted behind the app.
        // It is the single biggest reason a window reads as native, and it costs one hint plus
        // translucent chrome brushes. Windows falls back down the list on its own, and the opaque
        // fallback keeps the window readable if none of them is available.
        TransparencyLevelHint =
        [
            WindowTransparencyLevel.Mica,
            WindowTransparencyLevel.AcrylicBlur,
            WindowTransparencyLevel.None,
        ];
        TransparencyBackgroundFallback = new SolidColorBrush(Palette.OpaqueWindowFallback);
        Background = Palette.WindowBrush;

        var dock = new DockPanel();
        var toolbar = ShellToolbar.Build(
            action => DispatchNamedAction(action),
            SetFocusedTabPlacement,
            (profile, split) => Run(OpenProfileAsync(profile, split)),
            () => Settings.ShellProfiles.All);
        // The toolbar is the caption row's left half rather than a bar beneath the system one.
        // Two stacked bars is the most visible way an app can fail to look like Windows 11.
        _captionToolbar = toolbar;
        var help = ShellToolbar.BuildHelpButton(action => DispatchNamedAction(action), _updates);
        var caption = Chrome.TitleBar.Build(this, toolbar, out _captionTabsHost, help);
        DockPanel.SetDock(caption, Dock.Top);
        dock.Children.Add(caption);
        var statusBar = new Border
        {
            Background = Palette.SurfaceBrush,
            BorderBrush = Palette.EdgeBrush,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(Palette.GapMedium, 4),
            Child = BuildStatusBar(),
        };
        // Chrome lives where panes never do (CLAUDE.md section 6): a native window hosted in a pane
        // paints above anything Avalonia draws, so the status bar gets its own dock region.
        DockPanel.SetDock(statusBar, Dock.Bottom);
        dock.Children.Add(statusBar);
        dock.Children.Add(_canvas);
        Content = dock;

        // A maximised window with an extended client area is deliberately larger than the monitor,
        // by the resize border on each edge. Without this the caption buttons sit past the right
        // edge of the screen and cannot be clicked.
        dock.Bind(MarginProperty, this.GetObservable(OffScreenMarginProperty));

        EnableWindowDrop();

        // The canvas shows through the divider gutters, so it is the line between panes. The margin
        // is what makes the outermost panes tiles rather than a filled window: without it a pane
        // runs to the window edge on three sides and to the toolbar on the fourth, and the rounded
        // corners it now draws have nothing to sit against.
        _canvas.Margin = new Thickness(Palette.GapSmall, 4, Palette.GapSmall, Palette.GapSmall);
        // Gutters expose the desktop next to native app windows if this is translucent. Keep
        // the canvas opaque even when Mica is active in the caption above it.
        _canvas.Background = Palette.OpaqueWindowBrush;
        _canvas.PropertyChanged += (_, e) => { if (e.Property == BoundsProperty) Relayout(); };

        // Focus is explicit, and the OS is the authority on it (CLAUDE.md section 6). Without this
        // the shell only ever learns about focus it caused itself, so clicking into an Explorer
        // pane left it believing a terminal elsewhere was focused — and the next key, or the next
        // "close pane", acted on that terminal.
        PlatformServices.Foreground.Changed += OnForegroundWindowChanged;
        Opened += (_, _) => _foregroundWatch ??= PlatformServices.Foreground.Start();

        _updates.Changed += OnUpdateChanged;

        // A quiet check a few seconds after the window is up: late enough not to compete with
        // starting panes, and silent unless it actually finds something.
        Opened += (_, _) =>
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                Run(CheckOnStartAsync());
            };
            timer.Start();
        };

        // Say so when Windows could not give us the backdrop we asked for, rather than leaving
        // someone to wonder why their machine looks different from the screenshots.
        Opened += (_, _) =>
        {
            if (ActualTransparencyLevel == WindowTransparencyLevel.None)
                _message = Localization.Loc.T(
                    "Mica is unavailable on this system; using an opaque window",
                    "此系统不支持 Mica，已改用不透明窗口");
            _isActive = IsActive;
            UpdateBackdrop();
        };
        PropertyChanged += (_, change) =>
        {
            if (change.Property == ActualTransparencyLevelProperty) UpdateBackdrop();
        };
        _canvas.PointerPressed += BeginDividerDrag;
        _canvas.PointerMoved += ContinueDividerDrag;
        _canvas.PointerReleased += EndDividerDrag;

        // Tunnel first so the shell prefix wins before a focused terminal translates Ctrl+Shift+P
        // into terminal input. Pass-through keys continue down to the pane normally.
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        Opened += async (_, _) =>
        {
            ClampRestoredGeometry();
            _shellHwnd = WindowHandle.FromPlatformValue(TryGetPlatformHandle()?.Handle ?? IntPtr.Zero);
            try
            {
                await StartPanesAsync();
                _cwdCaptureTimer.Start();
                _startupReady.TrySetResult();
            }
            catch (Exception ex)
            {
                _startupReady.TrySetException(ex);
                throw;
            }
        };
        Closing += (_, e) =>
        {
            // One line, so a clean exit in the log can be told from a crash: a window closed by the
            // user reads differently from one closed by code.
            CrashLog.Write($"main window closing (programmatic: {e.IsProgrammatic}, reason: {e.CloseReason})", null);
            Shutdown(e);
        };
        // Moving the window changes no pane rectangle, so a full relayout — which rebuilds every
        // tab strip — is pure waste at mouse-move frequency. The one thing that must follow the
        // window is a foreign pane: its host is a separate top-level window positioned in SCREEN
        // coordinates, so it does not move with us for free.
        PositionChanged += (_, _) => FollowWindowMove();
        // Attach-mode windows sit above the shell but are not owned by it, so activating the shell
        // buries them. Re-assert placement (and z-order) whenever we come forward.
        Activated += (_, _) =>
        {
            _isActive = true;
            UpdateBackdrop();
            _session.Activate(this);
            _foreignProvider.Refresh();
            Relayout();

            // Back in WinMux: whatever was waiting to be said has been seen, or is now in front of
            // the user anyway.
            PlatformServices.ClearNotifications();
        };
        Deactivated += (_, _) =>
        {
            _isActive = false;
            UpdateBackdrop();
            Relayout();
        };
    }

    private void UpdateBackdrop()
    {
        Background = _isActive && ActualTransparencyLevel == WindowTransparencyLevel.Mica
            ? Palette.WindowBrush
            : Palette.OpaqueWindowBrush;
        CrashLog.Write($"backdrop {ActualTransparencyLevel}, active {_isActive}", null);
    }

    // ---------------- pane lifecycle ----------------

    private async Task StartPanesAsync()
    {
        // Restore sequentially. Foreign providers may need to distinguish a newly launched window
        // from already-running candidates; concurrent launches make that materially less reliable.
        foreach (var pane in _tree.Panes.ToList())
            await RestoreRuntimeAsync(pane);
        Relayout();
    }

    private async Task RestoreRuntimeAsync(Pane pane)
    {
        // A script is never re-run just because the window reopened. The pane shows what would run
        // and waits for an explicit click; the descriptor stays intact so autosave remains honest.
        if (pane.Restore.Extras.ContainsKey(ScriptKeys.Path))
        {
            AddRuntime(pane, new ScriptPendingRuntime(pane, () => RunPendingScriptAsync(pane)));
            return;
        }

        try
        {
            var runtime = await _providers.RestoreAsync(PaneProviderContext.FromPane(pane), _shutdown.Token);
            AddRuntime(pane, runtime);
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            var message = Localization.Loc.T($"could not restore provider '{pane.Kind}': {ex.Message}",
                $"无法恢复提供程序“{pane.Kind}”：{ex.Message}");
            _message = message;
            AddRuntime(pane, new UnavailablePaneRuntime(pane, message));
        }
    }

    private void AddRuntime(Pane pane, IPaneRuntime runtime)
    {
        if (runtime.PaneId != pane.Id || runtime.Kind != pane.Kind)
            throw new InvalidOperationException(
                $"Provider '{runtime.Kind}' returned a runtime for the wrong pane ({runtime.PaneId}).");

        _runtimes.Add(pane.Id, runtime);
        _canvas.Children.Add(runtime.View);
        var pendingState = 0;
        runtime.StateChanged += (_, _) =>
        {
            if (Interlocked.Exchange(ref pendingState, 1) != 0) return;
            Dispatcher.UIThread.Post(() =>
            {
                Interlocked.Exchange(ref pendingState, 0);
                if (_runtimes.GetValueOrDefault(pane.Id) == runtime) SyncRuntimeState(pane, runtime);
            }, DispatcherPriority.Background);
        };
        runtime.View.GotFocus += (_, _) =>
        {
            // Hiding a previously active group can dispatch a late focus event from its view.
            // Only a currently visible runtime can change the user's selected nested tabs.
            if (_tree.Focused == pane.Id || !runtime.View.IsVisible || !ArrangeShell().IsVisible(pane.Id)) return;
            _tree.Focus(pane.Id);
            Relayout();
        };
        if (runtime is ITerminalHandoffRuntime handoff)
        {
            handoff.TerminalHandoffRequested += (_, _) =>
                Dispatcher.UIThread.Post(() => _ = OpenTerminalHereAsync(runtime));
        }
        if (runtime is FileBrowserPaneRuntime browser)
        {
            browser.ScriptRunRequested += path => Run(AddScriptTabsAsync([path], target: pane.Id));
        }
        if (runtime is IPaneCloseRequest closeRequest)
        {
            closeRequest.CloseRequested += (_, _) =>
            {
                if (_runtimes.GetValueOrDefault(pane.Id) != runtime) return;
                _tree.Focus(pane.Id);
                _ = CloseFocusedAsync();
            };
        }
        WireAttention(pane, runtime);
        SyncRuntimeState(pane, runtime);
    }

    private void SyncRuntimeState(Pane pane, IPaneRuntime runtime)
    {
        // Keep the user's name for the pane across whatever the runtime reports about itself.
        var custom = pane.Restore.TitleIsCustom ? pane.Title : null;
        pane.Restore = runtime.CaptureRestoreDescriptor();
        if (custom is not null)
        {
            pane.Title = custom;
            pane.Restore = pane.Restore with { Title = custom, TitleIsCustom = true };
        }
        else if (!string.IsNullOrWhiteSpace(pane.Restore.Title))
        {
            pane.Title = pane.Restore.Title;
        }
        if (!string.IsNullOrWhiteSpace(runtime.StatusMessage))
        {
            _message = $"{pane.Title}: {runtime.StatusMessage}";
        }
        UpdateStatus();
        UpdateTabStrips(ArrangeShell());
        _session.RequestSave();
    }

    // ---------------- layout ----------------

    private StackNode? CaptionStack() =>
        _tree.Root is StackNode { TabStrip: TabStripPlacement.Top } root ? root : null;

    private Arrangement ArrangeShell() =>
        Layouter.Arrange(_tree.Root, _tree.Bounds, captionStack: CaptionStack());

    private Arrangement ArrangeShell(CoreRect bounds)
    {
        _tree.Bounds = bounds;
        return ArrangeShell();
    }

    private void Relayout()
    {
        if (_canvas.Bounds.Width < 4 || _canvas.Bounds.Height < 4) return;

        var arrangement = ArrangeShell(new CoreRect(0, 0, (int)_canvas.Bounds.Width, (int)_canvas.Bounds.Height));

        foreach (var pane in _tree.Panes)
        {
            if (!_runtimes.TryGetValue(pane.Id, out var runtime)) continue;
            var view = runtime.View;
            var visible = arrangement.IsVisible(pane.Id);
            var rect = arrangement[pane.Id];
            var contentRect = UpdatePaneHeader(pane, rect, visible);

            view.IsVisible = visible;
            if (visible)
            {
                Canvas.SetLeft(view, contentRect.X);
                Canvas.SetTop(view, contentRect.Y);
                view.Width = contentRect.Width;
                view.Height = contentRect.Height;
            }

            runtime.Arrange(new PaneArrangement(contentRect, visible));
        }

        foreach (var stale in _paneHeaders.Keys.Where(id => _tree.Find(id) is null).ToArray())
        {
            _canvas.Children.Remove(_paneHeaders[stale]);
            _paneHeaders.Remove(stale);
        }

        UpdateStatus();
        UpdateTabStrips(arrangement);
        _session.RequestSave();
    }

    /// <summary>
    /// Re-assert foreign window placement after the shell window moves. Everything else in the
    /// layout is expressed in canvas coordinates and has not changed.
    /// </summary>
    private void FollowWindowMove()
    {
        if (_canvas.Bounds.Width < 4 || _canvas.Bounds.Height < 4) return;

        var arrangement = ArrangeShell();
        foreach (var pane in _tree.Panes)
        {
            if (!_runtimes.TryGetValue(pane.Id, out var runtime)) continue;
            var rect = arrangement[pane.Id];
            runtime.Arrange(new PaneArrangement(PaneContentRect(pane, rect), arrangement.IsVisible(pane.Id)));
        }

        // The window's own bounds are persisted, so this still needs saving — just not per frame.
        _session.RequestSave();
    }

    private CoreRect PaneContentRect(Pane pane, CoreRect rect)
    {
        // A stack already names its panes in its reserved tab band. Split leaves need their own
        // band: an overlay would disappear behind an embedded native window.
        for (var node = _tree.Find(pane.Id)?.Parent; node is not null; node = node.Parent)
            if (node is StackNode) return rect;
        const int headerHeight = 28;
        return new CoreRect(rect.X, rect.Y + headerHeight, rect.Width,
            Math.Max(0, rect.Height - headerHeight));
    }

    private CoreRect UpdatePaneHeader(Pane pane, CoreRect rect, bool visible)
    {
        var content = PaneContentRect(pane, rect);
        var needsHeader = content.Y != rect.Y;
        if (!needsHeader)
        {
            if (_paneHeaders.Remove(pane.Id, out var old)) _canvas.Children.Remove(old);
            return content;
        }
        if (!_paneHeaders.TryGetValue(pane.Id, out var header))
        {
            var title = new TextBlock
            {
                FontSize = Palette.CaptionSize,
                FontWeight = FontWeight.SemiBold,
                Foreground = Palette.TextBrush,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0),
            };
            var menuButton = new Button
            {
                Content = Icons.More(),
                Width = 28,
                Height = 26,
                [ToolTip.TipProperty] = Localization.Loc.T("Pane actions", "窗格操作"),
            };
            menuButton.Classes.Add(Chrome.Theme.IconButton);
            var rename = new MenuItem { Header = Localization.Loc.T("Rename pane…", "重命名窗格…") };
            rename.Click += (_, _) => Run(RenamePaneAsync(pane.Id));
            var close = new MenuItem { Header = Localization.Loc.T("Close pane", "关闭窗格") };
            close.Click += (_, _) => Run(CloseTabAsync(pane.Id));
            var menu = new ContextMenu
            {
                ItemsSource = new Control[]
                {
                    rename, close,
                },
            };
            menuButton.Click += (_, _) => { menu.PlacementTarget = menuButton; menu.Open(menuButton); };
            var row = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(menuButton, Dock.Right);
            row.Children.Add(menuButton);
            row.Children.Add(title);
            header = new Border
            {
                Child = row,
                Background = Palette.RaisedBrush,
                BorderBrush = Palette.EdgeBrush,
                BorderThickness = new Thickness(0, 0, 0, 1),
            };
            _paneHeaders[pane.Id] = header;
            _canvas.Children.Add(header);
        }
        ((TextBlock)((DockPanel)header.Child!).Children[1]).Text = pane.Title;
        header.IsVisible = visible;
        Canvas.SetLeft(header, rect.X);
        Canvas.SetTop(header, rect.Y);
        header.Width = rect.Width;
        header.Height = content.Y - rect.Y;
        return content;
    }

    private void UpdateTabStrips(Arrangement arrangement)
    {
        // An OSC title update may arrive between pointer press and release. Keep those buttons
        // (and context menus) attached while refreshing metadata, focus or window activation.
        var previous = _tabStrips.ToList();
        _tabStrips.Clear();
        foreach (var handle in _dividerHandles) _canvas.Children.Remove(handle);
        _dividerHandles.Clear();
        UpdateFocusRing(arrangement);

        foreach (var divider in arrangement.Dividers)
        {
            var handle = DividerHandle.Build(divider);
            Canvas.SetLeft(handle, divider.Rect.X);
            Canvas.SetTop(handle, divider.Rect.Y);
            handle.Width = divider.Rect.Width;
            handle.Height = divider.Rect.Height;
            _canvas.Children.Add(handle);
            _dividerHandles.Add(handle);
        }

        var commands = new TabStripCommands(
            Activate: FocusPane,
            Rename: node => Run(RenameTabAsync(node)),
            CloseTab: CloseTabAsync,
            TogglePin: TogglePin,
            MoveTabToGroup: MoveTabToGroup,
            AddTab: stack => Run(AddTabToStackAsync(stack)),
            MoveStrip: SetTabPlacement,
            MoveTab: MoveTab,
            ResizeStrip: ResizeTabStrip,
            Dispatch: action => DispatchNamedAction(action),
            OpenProfile: (profile, split) => Run(OpenProfileAsync(profile, split)),
            Profiles: () => Settings.ShellProfiles.All,
            DropScriptFiles: (paths, index, stack) => Run(AddScriptTabsAsync(paths, index, stack)));

        var captionStack = CaptionStack();
        var canvasTop = captionStack is null ? 4 : 0;
        if (_canvas.Margin.Top != canvasTop)
            _canvas.Margin = new Thickness(Palette.GapSmall, canvasTop,
                Palette.GapSmall, Palette.GapSmall);
        _captionTabsHost.IsVisible = captionStack is not null;
        _captionToolbar.IsVisible = captionStack is null;
        if (captionStack is not null)
        {
            var captionStrip = new WinMux.Core.Layout.TabStrip(captionStack,
                new CoreRect(0, 0, Math.Max(0, (int)_captionTabsHost.Bounds.Width),
                    (int)Palette.CaptionHeight), TabStripPlacement.Top);
            if (_captionTabView is null || !TabStripView.TryRefresh(_captionTabView, captionStrip,
                    _tree.Focused, _attention.WaitingMessage, BadgeFor))
            {
                _captionTabView = TabStripView.Build(captionStrip, _tree.Focused, commands,
                    _attention.WaitingMessage, badge: BadgeFor, isCaption: true);
                _captionTabsHost.Content = _captionTabView;
            }
        }
        else if (_captionTabView is not null)
        {
            _captionTabsHost.Content = null;
            _captionTabView = null;
        }

        foreach (var strip in arrangement.TabStrips)
        {
            var view = previous.FirstOrDefault(v =>
                TabStripView.TryRefresh(v, strip, _tree.Focused, _attention.WaitingMessage, BadgeFor));
            if (view is null)
            {
                view = TabStripView.Build(strip, _tree.Focused, commands, _attention.WaitingMessage, badge: BadgeFor);
                _canvas.Children.Add(view);
            }
            else previous.Remove(view);
            Canvas.SetLeft(view, strip.Rect.X);
            Canvas.SetTop(view, strip.Rect.Y);
            view.Width = strip.Rect.Width;
            view.Height = strip.Rect.Height;
            _tabStrips.Add(view);
        }
        foreach (var obsolete in previous) _canvas.Children.Remove(obsolete);
    }

    /// <summary>
    /// Mark the focused pane, in the gutter around it.
    ///
    /// Two pixels, inflated outward, so the ring occupies the divider gap and the canvas margin and
    /// never a single pixel of any pane. <c>DividerThickness</c> is 6, so two adjacent rings still
    /// leave two pixels of gutter between them.
    /// </summary>
    private void UpdateFocusRing(Arrangement arrangement)
    {
        if (_focusRing is not null)
        {
            _canvas.Children.Remove(_focusRing);
            _focusRing = null;
        }

        if (!arrangement.IsVisible(_tree.Focused)) return;
        var rect = arrangement[_tree.Focused];
        if (rect.Width <= 0 || rect.Height <= 0) return;

        const int Thickness = 2;
        var joinedTop = CaptionStack() is not null || arrangement.TabStrips.Any(strip => strip.Placement == TabStripPlacement.Top &&
            strip.Rect.Bottom == rect.Y && strip.Rect.X == rect.X && strip.Rect.Width == rect.Width);
        var ring = new Border
        {
            BorderBrush = Palette.AccentBrush,
            BorderThickness = new Thickness(Thickness, joinedTop ? 0 : Thickness,
                Thickness, Thickness),
            CornerRadius = new CornerRadius(10),
            IsHitTestVisible = false,
        };

        Canvas.SetLeft(ring, rect.X - Thickness);
        Canvas.SetTop(ring, rect.Y - Thickness);
        ring.Width = rect.Width + Thickness * 2;
        ring.Height = rect.Height + Thickness * 2;

        // Before the pane views in z-order, so a native pane window still covers nothing of it and
        // an Avalonia pane does not paint over it either.
        _canvas.Children.Insert(0, ring);
        _focusRing = ring;
    }

    /// <summary>
    /// A button click cannot await. Without this the task is unobserved, so a provider that threw
    /// while creating a pane would leave the user looking at a button that did nothing and said
    /// nothing — exactly the silent failure CLAUDE.md section 8 rules out.
    /// </summary>
    private void Run(Task work) => _ = Observe(work);

    private async Task Observe(Task work)
    {
        try
        {
            await work;
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _message = ex.Message;
            UpdateStatus();
        }
    }

    /// <summary>
    /// Name a pane, or hand it back to whatever it wants to call itself.
    ///
    /// tmux binds this to `prefix ,` and so do we, because the people most likely to want it are
    /// the people who already have that in their fingers.
    /// </summary>
    /// <summary>
    /// Name what a tab holds.
    ///
    /// <para>
    /// A tab over a single pane names the pane, as it always has. A tab over a group or a split
    /// names <em>that node</em>, which it could not do before: the tab showed its first pane's
    /// title and renaming it renamed that pane, so a group of six machines called "CAD" could not
    /// be called anything but whatever its first machine was called — and renaming the outer tab
    /// silently renamed the inner one, because they were the same pane.
    /// </para>
    /// </summary>
    private async Task RenameTabAsync(LayoutNode node)
    {
        if (node is not LeafNode leaf)
        {
            await RenameGroupAsync(node);
            return;
        }

        await RenamePaneAsync(leaf.Pane.Id);
    }

    private async Task RenameGroupAsync(LayoutNode node)
    {
        var derived = node.Leaves().FirstOrDefault()?.Pane.Title ?? Localization.Loc.T("group", "分组");

        var prompt = new PromptWindow(
            node is StackNode ? Localization.Loc.T("Rename tab group", "重命名标签组") :
                Localization.Loc.T("Rename split", "重命名分栏"),
            Localization.Loc.T("What should this group be called? Without a name it is described by what is inside " +
                "it, and the name is saved with the session.",
                "请输入分组名称。留空时会根据组内内容显示名称。名称会随会话保存。"),
            node.Title,
            clearLabel: node.Title.Length > 0 ? Localization.Loc.T("Describe it by its contents", "根据内容命名") : null);

        await prompt.ShowDialog(this);

        if (prompt.Cleared)
        {
            node.Title = string.Empty;
            _message = Localization.Loc.T(
                $"the group will be described by its contents again ({derived})",
                $"标签组将重新按其内容命名（{derived}）");
        }
        else if (prompt.Result is { } name)
        {
            if (name.Length == 0)
            {
                _message = Localization.Loc.T("a group name cannot be empty", "标签组名称不能为空");
                UpdateStatus();
                return;
            }

            node.Title = name;
            _message = Localization.Loc.T($"renamed the group to \"{name}\"", $"标签组已重命名为“{name}”");
        }
        else
        {
            return;
        }

        Relayout();
        _session.RequestSave();
    }

    internal async Task RenamePaneAsync(PaneId target)
    {
        if (_tree.GetPane(target) is not { } pane)
        {
            _message = Localization.Loc.T("no pane to rename", "没有可重命名的窗格");
            UpdateStatus();
            return;
        }

        var prompt = new PromptWindow(
            Localization.Loc.T("Rename pane", "重命名窗格"),
            Localization.Loc.T("What should this pane be called? The name stays put even when the program inside " +
                "changes its own title, and it is saved with the session.",
                "请输入窗格名称。自定义名称会随会话保存，并在窗格内的程序改变标题时保留。"),
            pane.Title,
            clearLabel: pane.Restore.TitleIsCustom ? Localization.Loc.T("Use automatic name", "使用自动名称") : null);

        await prompt.ShowDialog(this);

        if (prompt.Cleared)
        {
            // Back to automatic. The next title the runtime reports wins, and until then the
            // current text stays so the tab does not go blank.
            pane.Restore = pane.Restore with { TitleIsCustom = false };
            _message = Localization.Loc.T("pane will use its automatic name again", "窗格将恢复自动名称");
        }
        else if (prompt.Result is { } name)
        {
            if (name.Length == 0)
            {
                _message = Localization.Loc.T("a pane name cannot be empty", "窗格名称不能为空");
                UpdateStatus();
                return;
            }

            pane.Title = name;
            pane.Restore = pane.Restore with { Title = name, TitleIsCustom = true };
            _message = Localization.Loc.T("renamed to " + name, "已重命名为 " + name);
        }
        else
        {
            return;
        }

        // A collapsed group can leave an explicit label on the leaf. Remove it only after the
        // user accepts a new pane name or automatic naming, never when the prompt is cancelled.
        if (_tree.Find(target) is { } leaf) leaf.Title = string.Empty;
        Relayout();
        _session.RequestSave();
    }

    private void FocusPane(PaneId pane)
    {
        _tree.Focus(pane);
        _attention.Seen(pane);
        Relayout();
        FocusActivePaneAfterLayout();
    }

    /// <summary>
    /// Give the keyboard to whichever pane the tree now considers focused, once it has been laid out.
    ///
    /// Two things here, and both were bugs. **After** the relayout, because selecting a tab makes a
    /// pane visible that was not, and focusing a control that has not been arranged does nothing at
    /// all — silently. And **posted**, because `Relayout` sets the geometry but Avalonia has not run
    /// its layout pass by the time it returns; at `Input` priority this runs after that pass, when
    /// there is something to focus.
    ///
    /// Switching to a tab holding a single terminal used to leave the keyboard pointing at the pane
    /// that was there before, so the first thing typed went somewhere else entirely.
    ///
    /// <para>
    /// It was a posted job at <c>DispatcherPriority.Input</c> until 2026-09-24, and that is a queue
    /// a busy pane can starve: a terminal posts a repaint at <c>Render</c> on every engine update,
    /// and a full-screen program — Claude Code, vim, a build — posts them faster than the dispatcher
    /// drains them. Input never gets a turn. The tab switched, because the relayout is synchronous,
    /// and the keyboard did not, so selecting a tab looked like it needed a second click.
    /// <c>DispatcherPriorityTests</c> pins that behaviour.
    /// </para>
    ///
    /// <para>
    /// So the layout is now run rather than waited for. <c>UpdateLayout</c> measures and arranges
    /// immediately, which is the only thing the wait was ever for, and the focus follows in the
    /// same call — no queue, nothing to starve, and nothing that depends on where Avalonia ranks
    /// one priority against another.
    /// </para>
    /// </summary>
    private void FocusActivePaneAfterLayout()
    {
        var target = _tree.Focused;
        _attention.Seen(target);
        UpdateLayout();
        _runtimes.GetValueOrDefault(target)?.Focus();
    }

    /// <summary>
    /// Pin or unpin a pane. A pinned pane is left alone by <c>close-pane</c> and loses the close
    /// button on its tab.
    ///
    /// Pinning is deliberately not a confirmation prompt. The thing worth preventing is the click
    /// or the keystroke that closes the wrong tab, and a dialog on every close would charge every
    /// tab for the one that mattered.
    /// </summary>
    private void TogglePin(PaneId id)
    {
        if (PaneOf(id) is not { } pane) return;

        pane.IsPinned = !pane.IsPinned;
        _message = pane.IsPinned
            ? Localization.Loc.T($"pinned “{pane.Title}”", $"已固定“{pane.Title}”")
            : Localization.Loc.T($"unpinned “{pane.Title}”", $"已取消固定“{pane.Title}”");
        Relayout();
        _session.RequestSave();
    }

    private Pane? PaneOf(PaneId id) => _tree.Panes.FirstOrDefault(p => p.Id == id);

    /// <summary>
    /// A tab dropped on a tab strip — the one it came from, or any other.
    ///
    /// The pane travels with its runtime still running, because the tree carries the same
    /// <see cref="Pane"/> across rather than making a new one: a terminal keeps its shell and its
    /// scrollback, a file browser keeps its directory.
    /// </summary>
    private void MoveTabToGroup(PaneId pane, StackNode target, int index)
    {
        if (!_tree.MoveTabToStack(pane, target, index)) return;

        Relayout();
        FocusActivePaneAfterLayout();
        _session.RequestSave();
    }

    /// <summary>Closing a tab is closing its pane, and goes through the same path.</summary>
    private async Task CloseTabAsync(PaneId pane)
    {
        FocusPane(pane);
        await CloseFocusedAsync();
    }

    /// <summary>
    /// The "+" on a stack's own tab strip. The new tab goes in <em>that</em> stack.
    ///
    /// It used to name a pane inside the stack's active child and add a tab beside it, which is the
    /// same thing only while that child is a single pane. With a tab group inside a tab group, the
    /// outer strip's "+" put its new tab in the inner group.
    /// </summary>
    private async Task AddTabToStackAsync(StackNode stack)
    {
        var pane = Pane.Empty();
        var runtime = await CreateNewRuntimeAsync(pane);
        var id = _tree.AddTabToStack(stack, pane);
        AddRuntime(pane, runtime);
        _message = Localization.Loc.T("new tab", "新建标签");
        Relayout();
        _runtimes.GetValueOrDefault(id)?.Focus();
    }

    private void SetTabPlacement(StackNode stack, TabStripPlacement placement)
    {
        if (stack.TabStrip == placement) return;
        stack.TabStrip = placement;
        _message = Localization.Loc.T(
            $"tabs moved to the {placement.ToString().ToLowerInvariant()}",
            $"标签栏已移到{placement switch
            {
                TabStripPlacement.Top => "顶部",
                TabStripPlacement.Bottom => "底部",
                TabStripPlacement.Left => "左侧",
                _ => "右侧",
            }}");
        Relayout();
    }

    private void ResizeTabStrip(StackNode stack, int width)
    {
        if (stack.TabStripWidth == width) return;
        stack.TabStripWidth = width;
        Relayout();
        _session.RequestSave();
    }

    /// <summary>The toolbar and keymap act on whichever stack holds the focused pane.</summary>
    private void SetFocusedTabPlacement(TabStripPlacement placement)
    {
        if (FindEnclosingStack(_tree.Find(_tree.Focused)) is not { } stack)
        {
            _message = Localization.Loc.T(
                "the focused pane is not in a tab group yet — use Tab this pane first",
                "当前窗格还不在标签组中 — 请先将其放入标签页");
            UpdateStatus();
            return;
        }
        SetTabPlacement(stack, placement);
    }

    /// <summary>A tab group whose tabs run down the side, created in one step.</summary>
    private Task AddVerticalTabAsync() =>
        AddTabGroupAsync(NewTerminalPane(),
            Localization.Loc.T("new tab group, tabs on the left", "新建标签组，标签在左侧"), TabStripPlacement.Left);

    /// <summary>
    /// Put the focused pane into a tab group of its own, and open <paramref name="pane"/> beside it.
    ///
    /// <para>
    /// Unlike a new tab, this always makes a group: a pane already in one gets a group nested inside
    /// it. That is what the toolbar's "Tab group" button has always said it does — "turn the focused
    /// pane into a tab group" — while actually adding another tab to the group the pane was in, on
    /// every press after the first.
    /// </para>
    ///
    /// <para>
    /// The placement is set on the group this made, which is the other half of the same fault: the
    /// vertical variant used to find the <em>enclosing</em> group and move its strip, so asking for
    /// a side-tabbed group while inside a top-tabbed one moved every tab of the existing group to
    /// the side instead.
    /// </para>
    /// </summary>
    private async Task AddTabGroupAsync(Pane pane, string message, TabStripPlacement? placement = null)
    {
        var runtime = await CreateNewRuntimeAsync(pane);
        var id = _tree.AddTabGroup(_tree.Focused, pane);
        AddRuntime(pane, runtime);

        if (FindEnclosingStack(_tree.Find(id)) is { } created)
            created.TabStrip = placement ?? Settings.ShellSettings.Current.DefaultTabPlacement;

        _message = message;
        Relayout();
        FocusActivePaneAfterLayout();
    }

    private static StackNode? FindEnclosingStack(LayoutNode? node)
    {
        for (var current = node?.Parent; current is not null; current = current.Parent)
            if (current is StackNode stack) return stack;
        return null;
    }

    private void BeginDividerDrag(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(_canvas).Properties.IsLeftButtonPressed) return;
        var point = e.GetPosition(_canvas);
        var arrangement = ArrangeShell();
        var divider = arrangement.Dividers.FirstOrDefault(item => item.Rect.Contains((int)point.X, (int)point.Y));
        if (divider.Split is null) return;

        _dragDivider = divider;
        _lastDragPoint = point;
        e.Pointer.Capture(_canvas);
        e.Handled = true;
    }

    private void ContinueDividerDrag(object? sender, PointerEventArgs e)
    {
        if (_dragDivider is not { } divider) return;
        var point = e.GetPosition(_canvas);
        var pixels = divider.Direction == SplitDirection.Columns ? point.X - _lastDragPoint.X : point.Y - _lastDragPoint.Y;
        var extent = SplitExtent(divider.Split, divider.Direction);
        if (extent > 0 && Math.Abs(pixels) >= 1)
        {
            _tree.ResizeDivider(divider, pixels / extent);
            _lastDragPoint = point;
            Relayout();
        }
        e.Handled = true;
    }

    private void EndDividerDrag(object? sender, PointerReleasedEventArgs e)
    {
        if (_dragDivider is null) return;
        _dragDivider = null;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private double SplitExtent(SplitNode split, SplitDirection direction)
    {
        var arrangement = ArrangeShell();
        var rectangles = split.Leaves()
            .Select(leaf => arrangement.PaneRects.GetValueOrDefault(leaf.Pane.Id))
            .Where(rect => !rect.IsEmpty)
            .ToList();
        if (rectangles.Count == 0) return 0;
        return direction == SplitDirection.Columns
            ? rectangles.Max(rect => rect.Right) - rectangles.Min(rect => rect.Left)
            : rectangles.Max(rect => rect.Bottom) - rectangles.Min(rect => rect.Top);
    }

    /// <summary>
    /// Three segments rather than one debug string: where you are, whether it is saved, and what
    /// the prefix will do. See <see cref="StatusBarModel"/> for why those three.
    /// </summary>
    private Control BuildStatusBar()
    {
        _statusPrefixChip = new Border
        {
            CornerRadius = Palette.ControlRadius,
            Padding = new Thickness(Palette.GapSmall, 2),
            Child = _statusPrefix,
        };

        var grid = new Grid
        {
            ColumnDefinitions =
            [
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto),
            ],
        };

        var left = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(new GridLength(2, GridUnitType.Star)),
                new ColumnDefinition(new GridLength(3, GridUnitType.Star))],
        };
        Grid.SetColumn(_statusLocation, 0);
        Grid.SetColumn(_statusMessage, 1);
        _statusMessage.Margin = new Thickness(Palette.GapMedium, 0, 0, 0);
        left.Children.Add(_statusLocation);
        left.Children.Add(_statusMessage);

        Grid.SetColumn(left, 0);
        Grid.SetColumn(_statusSession, 1);
        Grid.SetColumn(_statusPrefixChip, 2);
        grid.Children.Add(left);
        grid.Children.Add(_statusSession);
        grid.Children.Add(_statusPrefixChip);

        // A message that never clears is indistinguishable from the current state.
        _messageTimer.Tick += (_, _) =>
        {
            _messageTimer.Stop();
            _message = "";
            UpdateStatus();
        };

        // "saved 4s ago" has to keep counting, or it is a timestamp pretending to be a status.
        _statusTimer.Tick += (_, _) => UpdateStatus();
        _statusTimer.Start();

        return grid;
    }

    private void UpdateStatus()
    {
        var focused = _tree.GetPane(_tree.Focused);
        var text = StatusBarModel.Build(
            focused?.Title,
            focused?.Restore.Cwd,
            _session.SessionPath,
            _session.LastSavedAt,
            saving: false,
            prefixGesture: _keymap.PrefixDisplay,
            armed: _keymap.IsPrefixArmed,
            now: DateTimeOffset.UtcNow);

        _statusLocation.Text = text.Location;
        _statusSession.Text = text.Session;
        _statusPrefix.Text = text.Prefix;

        // Armed is a mode. A mode with no visible state is how a stray keystroke closes a pane.
        _statusPrefixChip.Background = _keymap.IsPrefixArmed ? Palette.AccentBrush : Brushes.Transparent;
        _statusPrefix.Foreground = _keymap.IsPrefixArmed ? Palette.OnAccentBrush : Palette.MutedTextBrush;

        _statusMessage.Text = _message;
        _statusMessage.IsVisible = _message.Length > 0;
        _statusMessage.Foreground = _messageKind == StatusMessageKind.Error
            ? Palette.DangerBrush
            : Palette.MutedTextBrush;

        if (_message.Length > 0)
        {
            _messageTimer.Stop();
            _messageTimer.Start();
        }
    }

    // ---------------- keys ----------------

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        // KeySymbol is what this keyboard produced, which is the only way a binding written as "%"
        // or ":" can work on a layout that does not put them where a US keyboard does.
        var wasArmed = _keymap.IsPrefixArmed;
        var route = _keymap.Route(new KeyStroke(e.Key, e.KeyModifiers), e.KeySymbol);
        if (TerminalDebugLog.Enabled)
        {
            TerminalDebugLog.Write($"Window key={e.Key} modifiers={e.KeyModifiers} keymap={route.Kind} handled={route.Handled} focused={FocusManager?.GetFocusedElement()?.GetType().Name}");
        }

        e.Handled = route.Handled;
        if (!route.Handled)
        {
            if (wasArmed != _keymap.IsPrefixArmed) UpdateStatus();
            return;
        }

        _message = route.Kind switch
        {
            KeymapRouteKind.PrefixArmed => "",
            KeymapRouteKind.UnboundPrefixedKey =>
                Localization.Loc.T("no binding for " + e.Key, "没有为 " + e.Key + " 绑定操作"),
            KeymapRouteKind.ActionDispatched when route.Dispatch is { Succeeded: false } failed => failed.Error ?? Localization.Loc.T("action failed", "操作失败"),
            _ => _message,
        };
        UpdateStatus();
    }

    private void RegisterActions()
    {
        _actions.RegisterAsync(ShellActionNames.SplitColumns,
            _ => new ValueTask(SplitFocusedAsync(SplitDirection.Columns)));
        _actions.RegisterAsync(ShellActionNames.SplitRows,
            _ => new ValueTask(SplitFocusedAsync(SplitDirection.Rows)));
        _actions.Register(ShellActionNames.FocusLeft, () => MoveFocus(FocusDirection.Left));
        _actions.Register(ShellActionNames.FocusRight, () => MoveFocus(FocusDirection.Right));
        _actions.Register(ShellActionNames.FocusUp, () => MoveFocus(FocusDirection.Up));
        _actions.Register(ShellActionNames.FocusDown, () => MoveFocus(FocusDirection.Down));
        _actions.RegisterAsync(ShellActionNames.ClosePane, _ => new ValueTask(CloseFocusedAsync()));
        _actions.Register(ShellActionNames.TogglePin, () => TogglePin(_tree.Focused));
        _actions.RegisterAsync(ShellActionNames.NewTab, _ => new ValueTask(AddTabAsync()));
        _actions.RegisterAsync(ShellActionNames.NewTabVertical, _ => new ValueTask(AddVerticalTabAsync()));
        _actions.RegisterAsync(ShellActionNames.NewTabGroup,
            _ => new ValueTask(AddTabGroupAsync(Pane.Empty(), Localization.Loc.T("new tab group", "新建标签组"))));
        _actions.RegisterAsync(ShellActionNames.RenamePane, _ => new ValueTask(RenamePaneAsync(_tree.Focused)));
        _actions.RegisterAsync(ShellActionNames.NewEmptyPane,
            _ => new ValueTask(AddTabAsync(Pane.Empty(), Localization.Loc.T("new empty pane", "新建空窗格"))));
        _actions.Register(ShellActionNames.MoveTabsTop, () => SetFocusedTabPlacement(TabStripPlacement.Top));
        _actions.Register(ShellActionNames.MoveTabsBottom, () => SetFocusedTabPlacement(TabStripPlacement.Bottom));
        _actions.Register(ShellActionNames.MoveTabsLeft, () => SetFocusedTabPlacement(TabStripPlacement.Left));
        _actions.Register(ShellActionNames.MoveTabsRight, () => SetFocusedTabPlacement(TabStripPlacement.Right));
        _actions.Register(ShellActionNames.NextTab, () => CycleTab(1));
        _actions.Register(ShellActionNames.PreviousTab, () => CycleTab(-1));
        _actions.RegisterAsync(ShellActionNames.ShowSettings, _ => new ValueTask(ShowSettingsAsync()));
        _actions.RegisterAsync(ShellActionNames.ShowConnections, _ => new ValueTask(ShowConnectionsAsync()));
        _actions.RegisterAsync(ShellActionNames.OpenSession, _ => new ValueTask(OpenSessionAsync()));
        _actions.RegisterAsync(ShellActionNames.SaveSession, _ => new ValueTask(SaveSessionAsync()));
        _actions.RegisterAsync(ShellActionNames.SaveSessionAs, _ => new ValueTask(SaveSessionAsAsync()));
        _actions.Register(ShellActionNames.ResizeLeft, () => ResizeFocused(FocusDirection.Left));
        _actions.Register(ShellActionNames.ResizeRight, () => ResizeFocused(FocusDirection.Right));
        _actions.Register(ShellActionNames.ResizeUp, () => ResizeFocused(FocusDirection.Up));
        _actions.Register(ShellActionNames.ResizeDown, () => ResizeFocused(FocusDirection.Down));
        _actions.Register(ShellActionNames.ShowPalette, ShowPalette);
        _actions.Register(ShellActionNames.FindInPane, ShowSearch);
        _actions.Register(ShellActionNames.ShowOpenWindows, ShowWindowTray);
        _actions.Register(ShellActionNames.ShowAbout, () => ShowAbout());
        _actions.Register(ShellActionNames.CheckForUpdates, () =>
        {
            if (!Update.UpdateService.Enabled)
            {
                ShowMessage(Localization.Loc.T(
                    "this build does not check for updates",
                    "此构建不检查更新"));
                return;
            }

            // Asked for by name, so it goes to the network even with automatic checks off, and
            // shows its answer where updates live rather than as a line in the status bar.
            ShowAbout();
            Run(_updates.CheckAsync(_shutdown.Token));
        });
        _actions.Register(ShellActionNames.InstallUpdate, () =>
        {
            ShowAbout();
            Run(DownloadUpdateAsync());
        });
        _actions.Register(ShellActionNames.OpenDocumentation, OpenDocumentation);
        _actions.Register(ShellActionNames.MoveTabEarlier, () => MoveTab(-1));
        _actions.Register(ShellActionNames.MoveTabLater, () => MoveTab(1));
        _actions.Register(ShellActionNames.SendPrefix, SendPrefix);
        _actions.RegisterAsync(ShellActionNames.NewTerminalCmd, _ => new ValueTask(AddTabAsync(TerminalProfiles.Cmd)));
        _actions.RegisterAsync(ShellActionNames.NewTerminalWindowsPowerShell,
            _ => new ValueTask(AddTabAsync(TerminalProfiles.WindowsPowerShell)));
        _actions.RegisterAsync(ShellActionNames.NewTerminalPowerShell,
            _ => new ValueTask(AddTabAsync(TerminalProfiles.PowerShell)));
        _actions.RegisterAsync(ShellActionNames.NewTerminalWsl, _ => new ValueTask(AddTabAsync(TerminalProfiles.Wsl)));
        _actions.RegisterAsync(ShellActionNames.NewFileBrowser, _ => new ValueTask(AddFileBrowserTabAsync()));
        _actions.RegisterAsync(ShellActionNames.OpenTerminalHere, _ => new ValueTask(OpenTerminalHereAsync()));
        _actions.RegisterAsync(ShellActionNames.RunScriptFile, _ => new ValueTask(OpenScriptFileAsync()));
        _actions.Register(ShellActionNames.ShowScripts, OpenScripts);
        _actions.RegisterAsync(ShellActionNames.ReloadScripts,
            _ => _scripts is null ? ValueTask.CompletedTask : new ValueTask(_scripts.ReloadAsync()));
        _actions.RegisterAsync(ShellActionNames.StopScript, _ => new ValueTask(StopFocusedScriptAsync()));
        _actions.RegisterAsync(ShellActionNames.RestartScript, _ => new ValueTask(RestartFocusedScriptAsync()));
        _actions.RegisterAsync(ShellActionNames.ConfigureCwdReporting,
            _ => new ValueTask(ShowCwdIntegrationAsync(onlyIfUnseen: false)));
        _actions.RegisterAsync(ShellActionNames.ToggleForeignHostStrategy,
            _ => new ValueTask(ToggleForeignHostStrategyAsync()));
    }

    internal ActionDispatchResult DispatchNamedAction(string actionName)
    {
        if (TryScriptRunAction(actionName, out var scriptResult))
        {
            // The keymap/palette path is fire-and-forget for an async run; the tab still appears.
            if (scriptResult is not null) return scriptResult;
            _ = RunScriptByIdAsync(ParseScriptId(actionName));
            return new ActionDispatchResult(actionName, ActionDispatchStatus.Executed);
        }

        var result = _actions.Dispatch(actionName);
        if (!result.Succeeded) _message = result.Error ?? Localization.Loc.T("action failed", "操作失败");
        UpdateStatus();
        return result;
    }

    internal async ValueTask<ActionDispatchResult> DispatchNamedActionAsync(
        string actionName,
        CancellationToken cancellationToken = default)
    {
        if (TryScriptRunAction(actionName, out var scriptResult))
        {
            if (scriptResult is not null) return scriptResult;
            await RunScriptByIdAsync(ParseScriptId(actionName), cancellationToken);
            return new ActionDispatchResult(actionName, ActionDispatchStatus.Executed);
        }

        var result = await _actions.DispatchAsync(actionName, cancellationToken);
        if (!result.Succeeded) _message = result.Error ?? Localization.Loc.T("action failed", "操作失败");
        UpdateStatus();
        return result;
    }

    private const string ScriptRunPrefix = "run-script:";

    private static bool TryScriptRunAction(string actionName, out ActionDispatchResult? failure)
    {
        failure = null;
        if (!actionName.StartsWith(ScriptRunPrefix, StringComparison.OrdinalIgnoreCase)) return false;
        var idText = actionName[ScriptRunPrefix.Length..];
        if (!ScriptId.TryCreate(idText, out _))
            failure = new ActionDispatchResult(actionName, ActionDispatchStatus.Failed, $"invalid script id '{idText}'");
        return true;
    }

    private static ScriptId ParseScriptId(string actionName) =>
        ScriptId.Create(actionName[ScriptRunPrefix.Length..]);

    private void ShowPalette()
    {
        // Asking for the palette while it is open means "I want the palette", not "I want another
        // palette". Raise the one that exists.
        if (_palette is { } open)
        {
            open.Activate();
            return;
        }

        var palette = new CommandPaletteWindow(
            _actions.RegisteredActions,
            action => DispatchNamedAction(action),
            _bindings);
        palette.Closed += (_, _) => _palette = null;
        _palette = palette;
        palette.ShowOver(this);
    }

    /// <summary>
    /// Follow the OS when it moves focus to a window one of our panes is standing in for.
    ///
    /// Only ever *records* the change; it never calls Focus back, because the window already has
    /// focus and asking for it again would be a cross-process window call on the UI thread, which
    /// ADR 0001 measured freezing the shell for six seconds against a wedged application.
    ///
    /// A window that belongs to no pane — the user alt-tabbed to their browser — is not interesting:
    /// WinMux's focused pane is where its keys will go when it is focused again, and moving it
    /// because the user left would be wrong.
    /// </summary>
    private void OnForegroundWindowChanged(ForegroundWindow foreground)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_shutdownStarted) return;

            var hosted = _runtimes
                .Where(entry => entry.Value is IHostedWindowPane)
                .Select(entry => (entry.Key, (IHostedWindowPane)entry.Value));

            if (FocusReconciliation.PaneFor(foreground, hosted, _tree.Focused) is not { } pane) return;

            _tree.Focus(pane);
            UpdateStatus();
            UpdateTabStrips(ArrangeShell());
        });
    }

    /// <summary>
    /// The tray of windows that are already open, which can be dragged onto a pane.
    ///
    /// Modeless on purpose: a modal dialog makes its owner uninteractive, so there would be nothing
    /// to drag onto. The existing modal picker stays for "attach into *this* pane", which is a
    /// different question with a different answer.
    /// </summary>
    private void ShowWindowTray()
    {
        if (_windowTray is { } open)
        {
            open.Activate();
            return;
        }

        var tray = new WindowPickerWindow(PlatformServices.Windows, [_shellHwnd, .. ClaimedWindows()], draggable: true);
        tray.Closed += (_, _) => _windowTray = null;
        _windowTray = tray;
        tray.Show(this);
        ShowMessage(Localization.Loc.T("drag a window onto a pane to put it there",
            "将窗口拖到窗格上即可放入其中"));
    }

    /// <summary>
    /// Accept a window dragged from the tray, into whichever pane it was dropped on.
    ///
    /// The drop point is in canvas coordinates and the arrangement is too, so the pane is found by
    /// asking the layout rather than by hit-testing controls — a pane hosting a native window has
    /// no Avalonia control under the pointer to find.
    /// </summary>
    private void EnableWindowDrop()
    {
        DragDrop.SetAllowDrop(_canvas, true);

        // 窗格可以自己处理拖放: 文件浏览器会把手放的外部文件当作"复制/移动进当前目录",
        // 并在冒泡阶段把事件标记为已处理. 那样脚本 Tab 永远轮不到, 落点在哪就决定了功能是否生效.
        // 因此在隧道阶段先认领"外部拖入的脚本", 让脚本在窗口任何位置都建成 Tab;
        // 从文件浏览器内部发起的拖拽和落在标签栏上的拖拽保持原有语义.
        _canvas.AddHandler(DragDrop.DragOverEvent, (object? _, DragEventArgs e) =>
        {
            if (!IsClaimableScriptDrop(e) || PaneAt(e.GetPosition(_canvas)) is null) return;

            e.DragEffects = DragDropEffects.Copy;
            e.Handled = true;
        }, RoutingStrategies.Tunnel);

        _canvas.AddHandler(DragDrop.DropEvent, (object? _, DragEventArgs e) =>
        {
            if (!IsClaimableScriptDrop(e)) return;
            if (PaneAt(e.GetPosition(_canvas)) is not { } pane) return;
            if (!ScriptDropRouter.TryGetScriptPaths(e, out var scripts)) return;

            e.DragEffects = DragDropEffects.Copy;
            e.Handled = true;
            Run(AddScriptTabsAsync(scripts, target: pane));
        }, RoutingStrategies.Tunnel);

        _canvas.AddHandler(DragDrop.DragOverEvent, (object? source, DragEventArgs e) =>
        {
            if (PaneAt(e.GetPosition(_canvas)) is null)
            {
                e.DragEffects = DragDropEffects.None;
            }
            else if (ScriptDropRouter.TryGetScriptPaths(e, out _))
            {
                e.DragEffects = DragDropEffects.Copy;
            }
            else if (e.DataTransfer?.Contains(WindowPickerWindow.WindowDragFormat) == true)
            {
                e.DragEffects = DragDropEffects.Move;
            }
            else
            {
                e.DragEffects = DragDropEffects.None;
            }
            e.Handled = true;
        });

        _canvas.AddHandler(DragDrop.DropEvent, (object? _, DragEventArgs e) =>
        {
            e.Handled = true;
            if (PaneAt(e.GetPosition(_canvas)) is not { } pane) return;

            if (ScriptDropRouter.TryGetScriptPaths(e, out var scripts))
            {
                e.DragEffects = DragDropEffects.Copy;
                Run(AddScriptTabsAsync(scripts, target: pane));
                return;
            }

            if (e.DataTransfer?.TryGetValue(WindowPickerWindow.WindowDragFormat) is not { } dragged) return;

            Run(ReplacePaneAsync(pane, AdoptedPane(dragged.Window), "attached " + dragged.Window.Title));
        });
    }

    /// <summary>
    /// True when a drag carries files from outside the app and at least one is a runnable script.
    ///
    /// Internal file-browser drags carry their own payload and keep their meaning (moving or copying
    /// a script inside the browser).
    /// </summary>
    private static bool IsClaimableScriptDrop(DragEventArgs e)
    {
        if (e.DataTransfer.TryGetValue(FileBrowser.FileBrowserPaneRuntime.PayloadFormat) is not null) return false;
        if (e.DataTransfer.TryGetFiles() is not { Length: > 0 }) return false;

        return ScriptDropRouter.TryGetScriptPaths(e, out _);
    }

    /// <summary>Which visible pane covers a point in canvas coordinates.</summary>
    private PaneId? PaneAt(Avalonia.Point point)
    {
        var arrangement = ArrangeShell();
        foreach (var pane in _tree.Panes)
        {
            if (!arrangement.IsVisible(pane.Id)) continue;
            var rect = arrangement[pane.Id];
            if (point.X >= rect.X && point.X < rect.X + rect.Width &&
                point.Y >= rect.Y && point.Y < rect.Y + rect.Height)
            {
                return pane.Id;
            }
        }

        return null;
    }

    /// <summary>
    /// Register any pane providers installed beside the executable.
    ///
    /// The point of the public `WinMux.Panes` contract is that a fourth pane kind needs no change
    /// to Core, the tree, persistence or the CLI (CLAUDE.md section 4). Until this, that was true
    /// and untestable, because nothing loaded one.
    ///
    /// Failures are collected and said out loud. A provider that does not appear and does not
    /// explain itself is worse than one that was never installed.
    /// </summary>
    private void LoadExternalProviders()
    {
        var result = ProviderCatalog.Load(kind => _providers.TryGet(kind, out _));

        foreach (var discovered in result.Providers)
        {
            try
            {
                _providers.Register(discovered.Provider);
            }
            catch (Exception ex)
            {
                _message = $"{discovered.Source}: {ex.Message}";
            }
        }

        if (result.Failures.Count > 0)
        {
            var first = result.Failures[0];
            var more = result.Failures.Count > 1
                ? Localization.Loc.T($" (and {result.Failures.Count - 1} more)", $"（另有 {result.Failures.Count - 1} 个）")
                : "";
            _message = Localization.Loc.T($"provider {first.Source} {first.Reason}{more}",
                $"提供程序 {first.Source} {first.Reason}{more}");
            _messageKind = StatusMessageKind.Error;
        }
        else if (result.Providers.Count > 0)
        {
            _message = Localization.Loc.T($"loaded {result.Providers.Count} pane provider(s): ",
                           $"已加载 {result.Providers.Count} 个窗格提供程序：") +
                       string.Join(", ", result.Providers.Select(p => p.Provider.Kind));
        }
    }

    /// <summary>
    /// Open the About window, or bring it forward. It checks for updates as it opens, the way a
    /// browser's does, unless automatic checks are off.
    /// </summary>
    private AboutWindow ShowAbout()
    {
        if (_about is { } open)
        {
            open.Activate();
            return open;
        }

        var about = new AboutWindow(
            _updates,
            () => Settings.ShellSettings.Current.CheckForUpdates,
            RestartIntoUpdate,
            Update.UpdateService.Enabled);
        about.Closed += (_, _) => _about = null;
        _about = about;
        about.Show(this);
        return about;
    }

    /// <summary>
    /// Find the update if it is not known yet, then download and verify it. Installing waits for
    /// the restart button: downloading is harmless, restarting closes every program in a pane.
    /// </summary>
    private async Task DownloadUpdateAsync()
    {
        if (_updates.State == UpdateState.ReadyToRestart) return;
        if (_updates.State != UpdateState.Available) await _updates.CheckAsync(_shutdown.Token);
        if (_updates.State == UpdateState.Available) await _updates.DownloadAsync(_shutdown.Token);
    }

    /// <summary>
    /// Put the downloaded update in place: save the session, hand the files to the swap script,
    /// and close so that it can run. The script starts WinMux again either way.
    ///
    /// No further question. The button says "Restart WinMux" beneath a line saying programs in panes
    /// are closed and started again; asking a second time teaches people to click through both.
    /// </summary>
    private void RestartIntoUpdate() => _ = RestartIntoUpdateAsync();

    private async Task RestartIntoUpdateAsync()
    {
        try
        {
            if (_updates is not { State: UpdateState.ReadyToRestart, StagedDirectory: { } staged, Release: { } release })
                return;

            // Persistence is priority 1; do it before handing control to a script that will end us.
            var saved = await _session.SaveNowAsync();
            if (!saved.Succeeded)
            {
                ShowMessage(Localization.Loc.T("the update is downloaded but the session could not be saved: ",
                        "更新已下载，但会话无法保存：") +
                    saved.Error?.Message, StatusMessageKind.Error);
                return;
            }

            if (!UpdateInstaller.LaunchSwapAndExit(staged, _session.SessionPath, release.Version.ToString()))
            {
                ShowMessage(Localization.Loc.T("the update is downloaded but the installer could not be started",
                    "更新已下载，但安装程序无法启动"), StatusMessageKind.Error);
                return;
            }

            _closingForUpdate = true;
            _about?.Close();
            Close();
        }
        catch (Exception ex)
        {
            ShowMessage(Localization.Loc.T("could not restart into the update: ", "无法重启以进入更新：") + ex.Message,
                StatusMessageKind.Error);
        }
    }

    /// <summary>
    /// Say that an update exists, in a window.
    ///
    /// <para>
    /// It was a line in the status bar reading "Ctrl+Shift+P then : and \"Install update\"", six seconds
    /// after startup, while the user is looking at their panes. Reported as the update check not
    /// returning an "update available" window — and it never had: the check works, and always did,
    /// but the only thing it produced was a sentence nobody was looking at.
    /// </para>
    ///
    /// <para>
    /// Once per version per run. An application that asks again every time it checks is one people
    /// learn to dismiss without reading, which is the same as not asking. Accepting opens the About
    /// window and starts the download there, where its progress and the restart button are.
    /// </para>
    /// </summary>
    private async Task OfferUpdateAsync(ReleaseVersion version)
    {
        if (_about is not null || !_updateOffer.ShouldOffer(version)) return;

        var take = await NoticeWindow.ConfirmAsync(
            this,
            Localization.Loc.T($"WinMux {version} is available", $"WinMux {version} 已可用"),
            Localization.Loc.T(
                $"You are running {UpdateService.Current}. WinMux downloads the release and checks it " +
                "against its published checksum; you choose when to restart. Your layout is saved and " +
                "restored, but programs running in panes are closed and started again.",
                $"当前运行的是 {UpdateService.Current}。WinMux 会下载该版本，并按发布方公布的校验和核对；" +
                "何时重启由你决定。布局会保存并恢复，但窗格中正在运行的程序会关闭并重新启动。"),
            Localization.Loc.T("Download", "下载"),
            Localization.Loc.T("Not now", "暂不"));

        if (!take) return;
        ShowAbout();
        await _updates.DownloadAsync(_shutdown.Token);
    }

    /// <summary>So the offer is made once per version rather than on every check.</summary>
    private readonly Update.UpdateOffer _updateOffer = new();

    /// <summary>The documentation site, which is where anything longer than a tooltip lives.</summary>
    private void OpenDocumentation()
    {
        if (!Links.Open(Links.Documentation))
            ShowMessage(Localization.Loc.T("could not open " + Links.Documentation,
                "无法打开 " + Links.Documentation), StatusMessageKind.Error);
    }

    /// <summary>
    /// The quiet check a few seconds after start. Silent unless it finds something — an application
    /// that announces "you are up to date" on every launch is one people learn to ignore — and
    /// absent entirely when automatic checks are off.
    /// </summary>
    private async Task CheckOnStartAsync()
    {
        // Off in this fork: the feed points at the upstream project, so an offer here could only
        // replace this build with one that lacks its changes.
        if (!Update.UpdateService.Enabled) return;

        if (!Settings.ShellSettings.Current.CheckForUpdates) return;

        await _updates.CheckAsync(_shutdown.Token);
        switch (_updates.State)
        {
            case UpdateState.Available when _updates.Release is { } release:
                ShowMessage(Localization.Loc.T($"WinMux {release.Version} is available — Help → About WinMux",
                    $"WinMux {release.Version} 已可用 — 帮助 → 关于 WinMux"));
                await OfferUpdateAsync(release.Version);
                break;

            case UpdateState.NotInstallable when _updates.Release is { } unavailable:
                ShowMessage(
                    Localization.Loc.T($"WinMux {unavailable.Version} is published but has no build for this machine",
                        $"WinMux {unavailable.Version} 已发布，但没有适用于这台计算机的版本"),
                    StatusMessageKind.Error);
                break;
        }
    }

    /// <summary>
    /// A download that finishes or fails while the About window is closed still has to be heard
    /// about, or "you can close this window; the download carries on" would be a way to lose it.
    /// </summary>
    private void OnUpdateChanged()
    {
        if (_about is not null || _closingForUpdate) return;

        if (_updates is { State: UpdateState.ReadyToRestart, Release: { } release })
            ShowMessage(Localization.Loc.T(
                $"WinMux {release.Version} is downloaded — Help → About WinMux to restart into it",
                $"WinMux {release.Version} 已下载 — 帮助 → 关于 WinMux 可重启进入更新"));
        else if (_updates is { State: UpdateState.Failed, Decision.Outcome: UpdateOutcome.UpdateAvailable })
            ShowMessage(Localization.Loc.T("the update did not download: ", "更新未能下载：") + _updates.Error,
                StatusMessageKind.Error);
    }

    /// <summary>Reorder the focused tab within its strip.</summary>
    private void MoveTab(int delta)
    {
        if (!_tree.MoveTab(delta))
        {
            _message = Localization.Loc.T("the focused pane cannot move any further in its tab group",
                "当前窗格在标签组中已无法继续移动");
            UpdateStatus();
            return;
        }

        Relayout();
    }

    /// <summary>
    /// Open the find bar over the focused terminal.
    ///
    /// Only terminals: a file browser has its own filtering and a foreign application is not ours
    /// to search. Saying so is better than opening a bar that would never match anything.
    /// </summary>
    private void ShowSearch()
    {
        if (_search is { } open)
        {
            open.Activate();
            return;
        }

        if (_runtimes.GetValueOrDefault(_tree.Focused)?.View is not TerminalPaneControl terminal)
        {
            ShowMessage(Localization.Loc.T("the focused pane is not a terminal, so there is nothing to search",
                "当前窗格不是终端，因此没有可搜索的内容"));
            return;
        }

        var bounds = ArrangeShell(new CoreRect(0, 0, (int)_canvas.Bounds.Width, (int)_canvas.Bounds.Height))
            [_tree.Focused];

        var search = new TerminalSearchWindow(terminal);
        search.Closed += (_, _) => _search = null;
        _search = search;
        search.ShowOver(this, new Avalonia.Rect(
            _canvas.Bounds.X + bounds.X,
            _canvas.Bounds.Y + bounds.Y,
            bounds.Width,
            bounds.Height));
    }

    private void SendPrefix()
    {
        if (_runtimes.GetValueOrDefault(_tree.Focused) is ITerminalInputRuntime terminal && _keymap.Prefix is { } prefix)
            _ = terminal.SendPrefixAsync(prefix, _shutdown.Token);
        else
            _message = Localization.Loc.T("the focused pane does not accept terminal input",
                "当前窗格不接受终端输入");
    }

    private async Task ToggleForeignHostStrategyAsync()
    {
        if (_runtimes.GetValueOrDefault(_tree.Focused) is not IForeignHostStrategyRuntime app ||
            app.EffectiveStrategy is not { } current)
        {
            _message = Localization.Loc.T("the focused pane is not a ready foreign application",
                "当前窗格不是就绪的外部应用程序");
            UpdateStatus();
            return;
        }

        var target = current == HostStrategy.Embed ? HostStrategy.Attach : HostStrategy.Embed;
        _message = Localization.Loc.T($"switching foreign pane to {target.ToString().ToLowerInvariant()}…",
            $"正在将外部窗格切换为 {target.ToString().ToLowerInvariant()}…");
        UpdateStatus();
        try
        {
            var result = await app.SwitchStrategyAsync(target, _shutdown.Token);
            _message = result.Message;
            _session.RequestSave();
            Relayout();
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
        {
        }
    }

    private Pane NewTerminalPane(TerminalProfile? profile = null, string? directory = null)
    {
        var focused = _tree.GetPane(_tree.Focused);
        var cwd = directory is { Length: > 0 }
            ? new WorkingDirectory(directory, CwdSource.LaunchDirectory, DateTimeOffset.UtcNow)
            : focused?.Restore.Cwd;
        // Inherit from the focused terminal first — "another one of these" is almost always what a
        // split means — and fall back to the profile the user chose in settings.
        profile ??= focused?.Kind == PaneKind.Terminal && !string.IsNullOrWhiteSpace(focused.Restore.Program)
            ? new TerminalProfile(focused.Title, focused.Restore.Program!, focused.Restore.Args)
            : Settings.ShellProfiles.DefaultTerminal() is { } configured
                ? new TerminalProfile(configured.Name, configured.Program, configured.Args)
                : TerminalProfiles.Cmd;
        var pane = Pane.Terminal(profile.Name, profile.Program,
            cwd is { IsKnown: true }
                ? new WorkingDirectory(cwd.Path, CwdSource.LaunchDirectory, DateTimeOffset.UtcNow)
                : null);
        pane.Restore = pane.Restore with { Args = profile.Arguments };
        var normalized = ExecutablePathResolver.ResolveTerminalDescriptor(pane.Restore);
        if (normalized.Succeeded)
        {
            pane.Restore = normalized.Descriptor;
        }
        else
        {
            _message = normalized.Error ?? Localization.Loc.T($"could not resolve {profile.Program}",
                $"无法解析 {profile.Program}");
        }
        return pane;
    }

    private Pane NewFileBrowserPane(string? directory = null)
    {
        directory ??= _runtimes.GetValueOrDefault(_tree.Focused) is ITerminalHandoffRuntime browser
            ? browser.TerminalHandoffDirectory
            : _tree.GetPane(_tree.Focused)?.Restore.Cwd is { IsKnown: true } cwd
                ? cwd.Path
                : Environment.CurrentDirectory;
        directory ??= Environment.CurrentDirectory;
        return new Pane(PaneId.New(), PaneKind.FileBrowser, Localization.Loc.T("files", "文件"), new RestoreDescriptor
        {
            Kind = PaneKind.FileBrowser,
            Title = Localization.Loc.T("files", "文件"),
            Extras = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [FileBrowserModel.CurrentDirectoryExtra] = directory,
                [FileBrowserModel.SelectedPathExtra] = string.Empty,
            },
        });
    }

    private async Task<IPaneRuntime> CreateNewRuntimeAsync(Pane pane)
    {
        try
        {
            return await _providers.CreateAsync(PaneProviderContext.FromPane(pane), _shutdown.Token);
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _message = Localization.Loc.T($"could not create {pane.Kind} pane: {ex.Message}",
                $"无法创建 {pane.Kind} 窗格：{ex.Message}");
            UpdateStatus();
            throw new InvalidOperationException(_message, ex);
        }
    }

    private Task SplitFocusedAsync(SplitDirection direction) =>
        SplitFocusedAsync(direction, NewTerminalPane(),
            direction == SplitDirection.Columns
                ? Localization.Loc.T("split into columns", "已拆分为列")
                : Localization.Loc.T("split into rows", "已拆分为行"));

    private async Task SplitFocusedAsync(SplitDirection direction, Pane pane, string message)
    {
        var runtime = await CreateNewRuntimeAsync(pane);
        var id = _tree.Split(_tree.Focused, direction, pane);
        AddRuntime(pane, runtime);
        _message = message;
        Relayout();
        _runtimes.GetValueOrDefault(id)?.Focus();
    }

    /// <summary>
    /// Open a profile in a new tab. The single entry point every surface uses, so the toolbar, the
    /// palette, an empty pane's launcher and the CLI cannot drift apart.
    /// </summary>
    internal Task OpenProfileAsync(Core.Settings.LaunchProfile profile, bool split = false,
        SplitDirection direction = SplitDirection.Columns)
    {
        var inherited = _tree.GetPane(_tree.Focused)?.Restore.Cwd;
        var pane = ProfilePaneFactory.Create(profile, inherited);
        return split
            ? SplitFocusedAsync(direction, pane,
                Localization.Loc.T($"opened {profile.Name}", $"已打开 {profile.Name}"))
            : AddTabAsync(pane, Localization.Loc.T("opened " + profile.Name, "已打开 " + profile.Name));
    }

    internal Task OpenProfileAsync(string profileId)
    {
        if (Settings.ShellProfiles.ById(profileId) is not { } profile)
        {
            _message = Localization.Loc.T($"no profile called \"{profileId}\"", $"没有名为“{profileId}”的启动配置");
            UpdateStatus();
            return Task.CompletedTask;
        }
        return OpenProfileAsync(profile);
    }

    /// <summary>
    /// Swap one pane for another in place, keeping its position in the tree.
    ///
    /// This is how an empty pane becomes something: the layout the user built stays exactly as it
    /// is, and only the contents change.
    /// </summary>
    private async Task ReplacePaneAsync(PaneId target, Pane replacement, string message)
    {
        if (_tree.Find(target)?.Pane is not { } previous) return;

        // Before the runtime is created, so a terminal starts out knowing its title is the user's
        // and never overwrites it with the one the shell reports.
        replacement.KeepCustomTitleOf(previous);

        var runtime = await CreateNewRuntimeAsync(replacement);

        if (_runtimes.TryGetValue(target, out var existing))
        {
            var closed = await CloseRuntimeSafelyAsync(existing, PaneCloseReason.PaneRemoved);
            if (!closed.Succeeded)
            {
                await runtime.DisposeAsync();
                _message = Localization.Loc.T("kept the pane because it could not close safely: ",
                    "保留了该窗格，因为它无法安全关闭：") + closed.Message;
                UpdateStatus();
                return;
            }
            await RemoveRuntimeAsync(target);
        }

        _tree.ReplacePane(target, replacement);
        AddRuntime(replacement, runtime);
        _tree.Focus(replacement.Id);
        _message = message;
        Relayout();
        _runtimes.GetValueOrDefault(replacement.Id)?.Focus();
    }

    /// <summary>
    /// The pane kinds an empty pane may offer directly: every registered provider that says it can
    /// be chosen, which is how an external provider reaches the launcher without this file knowing
    /// it exists (ADR 0012).
    /// </summary>
    private IReadOnlyList<(PaneKind Kind, string Name)> OfferablePaneKinds() =>
        _providers.Providers
            .Where(provider => provider.IsOfferedDirectly)
            .Select(provider => (provider.Kind, provider.DisplayName))
            .OrderBy(entry => entry.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

    /// <summary>Put a bare pane kind into a pane — a provider's own kind, with no profile behind it.</summary>
    private Task OpenPaneKindInAsync(PaneId target, PaneKind kind)
    {
        if (kind == PaneKind.FileBrowser)
        {
            return ReplacePaneAsync(
                target,
                NewFileBrowserPane(_tree.GetPane(_tree.Focused)?.Restore.Cwd.Path),
                "opened the file browser");
        }

        var pane = new Pane(PaneId.New(), kind, kind.Value, new RestoreDescriptor
        {
            Kind = kind,
            Title = kind.Value,
        });

        return ReplacePaneAsync(target, pane,
            Localization.Loc.T("opened " + kind.Value, "已打开 " + kind.Value));
    }

    /// <summary>
    /// Set up a connection and open it here, without a detour through settings.
    ///
    /// The launcher listed saved connections and offered no way to make one, so a user with none had
    /// no route to SSH, Remote Desktop, SFTP or FTP from the screen whose job is to offer what a
    /// pane can hold. The profile is saved as well as opened, because a connection worth making once
    /// is almost always worth having in the list.
    /// </summary>
    private async Task ConnectInPaneAsync(PaneId target, Core.Settings.ProfileKind kind)
    {
        var editor = new ProfileEditorWindow(new Core.Settings.LaunchProfile
        {
            Id = string.Empty,
            Name = string.Empty,
            Program = string.Empty,

            // Already on the kind the user pressed, so the dialog opens showing the fields that
            // protocol needs rather than asking them to find it in a list first.
            Kind = kind,
        });

        await editor.ShowDialog(this);
        if (editor.Result is not { } profile) return;

        // Add reports a save failure rather than throwing; the connection still opens either way,
        // because refusing to honour what the user just set up would be the worse half.
        if (Settings.ShellProfiles.Add(profile) is { } problem) _message = problem;

        await ReplacePaneAsync(
            target,
            ProfilePaneFactory.Create(profile, _tree.GetPane(_tree.Focused)?.Restore.Cwd),
            Localization.Loc.T("opened " + profile.Name, "已打开 " + profile.Name));
    }

    private async Task ChooseApplicationForAsync(PaneId target)
    {
        var picker = new AppPickerWindow(PlatformServices.Apps, PlatformServices.AppIcons);
        await picker.ShowDialog(this);
        if (picker.Result is not { } app) return;

        // Opened without becoming a profile: putting something in a pane once should not require
        // curating a list first. "Add application…" in Settings is there when it is worth keeping.
        await ReplacePaneAsync(target, ProfilePaneFactory.Create(new Core.Settings.LaunchProfile
        {
            Id = Core.Settings.LaunchProfile.MakeId(app.Name),
            Name = app.Name,
            Kind = Core.Settings.ProfileKind.Application,
            Program = app.Program,
            Args = app.Arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries),
            WorkingDirectory = app.WorkingDirectory,
        }), Localization.Loc.T("opened " + app.Name, "已打开 " + app.Name));
    }

    private async Task AttachWindowToAsync(PaneId target)
    {
        var picker = new WindowPickerWindow(PlatformServices.Windows, [_shellHwnd, .. ClaimedWindows()]);
        await picker.ShowDialog(this);
        if (picker.Result is not { } window) return;

        await ReplacePaneAsync(target, AdoptedPane(window),
            Localization.Loc.T("attached " + window.Title, "已附加 " + window.Title));
    }

    /// <summary>
    /// A pane for a window that already exists.
    ///
    /// The handle goes in as a launch-time instruction, and the program path goes in as the restore
    /// descriptor — so this session adopts the window that is there now, and the next session starts
    /// the same program instead of chasing a handle that will not exist. Without a readable path,
    /// which an elevated process will not give, restoring lands on an empty pane that says why.
    /// </summary>
    private static Pane AdoptedPane(Platform.AdoptableWindow window)
    {
        var extras = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["adopt_window"] = window.Window.Value.ToString(),
        };
        if (window.ProgramPath.Length == 0)
            extras["note"] = "This pane held an attached window. WinMux could not read that " +
                             "program's path, so it cannot be reopened automatically.";

        return new Pane(PaneId.New(), PaneKind.ForeignApp, window.Title, new RestoreDescriptor
        {
            Kind = PaneKind.ForeignApp,
            Title = window.Title,
            Program = window.ProgramPath,
            Strategy = HostStrategy.Embed,
            Extras = extras,
        });
    }

    private IEnumerable<WindowHandle> ClaimedWindows() =>
        _runtimes.Keys.Select(id => _tree.GetPane(id)).OfType<Pane>()
            .Select(pane => pane.Restore.Extras.TryGetValue("adopt_window", out var text) &&
                            long.TryParse(text, out var value)
                ? WindowHandle.FromPlatformValue((nint)value)
                : WindowHandle.None)
            .Where(handle => !handle.IsNone);

    /// <summary>
    /// A new tab is an **empty** pane, not a terminal.
    ///
    /// CLAUDE.md section 5a: an empty pane is a first-class state, and "make a pane, then decide" is
    /// a supported workflow rather than a gap. A new tab that silently became cmd made that state
    /// unreachable from the one control everybody presses, and assumed the answer to a question the
    /// user had not been asked. The empty pane offers profiles, the application catalogue and the
    /// windows already open, so a terminal is still one click away — and `Ctrl+Shift+P 1`–`5` open a
    /// specific shell directly for anyone who knows what they want.
    /// </summary>
    private Task AddTabAsync() => AddTabAsync(Pane.Empty(), Localization.Loc.T("new tab", "新建标签"));

    private Task AddTabAsync(TerminalProfile profile) =>
        AddTabAsync(NewTerminalPane(profile),
            Localization.Loc.T("new " + profile.Name + " tab", "新建 " + profile.Name + " 标签"));

    private Task AddFileBrowserTabAsync() =>
        AddTabAsync(NewFileBrowserPane(), Localization.Loc.T("new file-browser tab", "新建文件浏览器标签"));

    private async Task AddTabAsync(Pane pane, string message, PaneId? beside = null)
    {
        var runtime = await CreateNewRuntimeAsync(pane);
        var target = beside ?? _tree.Focused;
        var existing = FindEnclosingStack(_tree.Find(target));
        var id = _tree.AddTab(target, pane);

        // A group that already existed keeps whatever placement it was given; only a brand new one
        // takes the default, so changing the setting never rearranges someone's open layout.
        if (existing is null && FindEnclosingStack(_tree.Find(id)) is { } created)
            created.TabStrip = Settings.ShellSettings.Current.DefaultTabPlacement;
        AddRuntime(pane, runtime);
        _message = message;
        Relayout();
        _runtimes.GetValueOrDefault(id)?.Focus();
    }

    /// <summary>
    /// Opens one or more dropped scripts as terminal tabs.
    ///
    /// A single script dropped on an empty pane replaces it, matching how every other pane kind
    /// fills an empty pane. Anything else becomes a new tab in the target stack, at the drop index
    /// when the tab strip supplied one.
    /// </summary>
    private async Task AddScriptTabsAsync(
        IReadOnlyList<string> paths,
        int? index = null,
        StackNode? stack = null,
        PaneId? target = null)
    {
        if (paths.Count == 0) return;

        var origin = target ?? (stack is null || stack.Active.Leaves().Any(leaf => leaf.Pane.Id == _tree.Focused)
            ? _tree.Focused
            : stack.Active.ActiveLeaf().Pane.Id);
        if (PaneOf(origin)?.Kind == PaneKind.FileBrowser)
        {
            foreach (var path in paths)
                await AddScriptFromBrowserAsync(origin, path);
            return;
        }

        if (target is { } targetId &&
            PaneOf(targetId) is { Kind: var kind } targetPane &&
            kind == PaneKind.Empty &&
            paths.Count == 1)
        {
            await ReplacePaneAsync(
                targetId,
                ScriptPaneFactory.Create(paths[0]),
                Localization.Loc.T("ran " + Path.GetFileName(paths[0]), "已运行 " + Path.GetFileName(paths[0])));
            return;
        }

        stack ??= target is { } id
            ? FindEnclosingStack(_tree.Find(id))
            : FindEnclosingStack(_tree.Find(_tree.Focused));

        var beside = stack?.Leaves().FirstOrDefault()?.Pane.Id;
        for (var i = 0; i < paths.Count; i++)
        {
            var pane = ScriptPaneFactory.Create(paths[i]);
            await AddTabAsync(pane, Localization.Loc.T("ran " + Path.GetFileName(paths[i]),
                "已运行 " + Path.GetFileName(paths[i])), beside);

            if (index is int at && stack is not null)
                MoveTabToGroup(pane.Id, stack, at + i);
        }
    }

    /// <summary>将目录中运行的脚本放到左侧终端组，必要时创建左侧窗格。</summary>
    private async Task AddScriptFromBrowserAsync(PaneId browser, string path)
    {
        if (_tree.Find(browser) is null) return;

        var pane = ScriptPaneFactory.Create(path);
        var message = Localization.Loc.T("ran " + Path.GetFileName(path), "已运行 " + Path.GetFileName(path));
        var runtime = await CreateNewRuntimeAsync(pane);
        if (_tree.Find(browser) is not { } leaf)
        {
            await runtime.DisposeAsync();
            return;
        }

        // 启动终端期间可能另一个脚本已经创建左侧窗格，提交布局时重新查找。
        var terminal = FindTerminalLeftOfBrowser(leaf);
        var existingStack = terminal is { } idToJoin ? _tree.Find(idToJoin)?.Parent as StackNode : null;
        var id = terminal is { } existing
            ? _tree.AddTab(existing, pane)
            : _tree.Split(browser, SplitDirection.Columns, pane, before: true);
        if (terminal is not null && existingStack is null && _tree.Find(id)?.Parent is StackNode scriptStack)
            scriptStack.TabStrip = Settings.ShellSettings.Current.DefaultTabPlacement;
        AddRuntime(pane, runtime);
        _message = message;
        Relayout();
        runtime.Focus();
    }

    /// <summary>沿目录窗格的祖先向上查找左侧终端，跳过包含文件浏览器的标签组。</summary>
    internal static PaneId? FindTerminalLeftOfBrowser(LeafNode browser)
    {
        for (LayoutNode branch = browser; branch.Parent is { } parent; branch = parent)
        {
            if (parent is not SplitNode { Direction: SplitDirection.Columns } split) continue;
            for (var i = split.IndexOf(branch) - 1; i >= 0; i--)
            {
                var terminal = split.Children[i].ActiveLeaf();
                if (terminal.Pane.Kind == PaneKind.Terminal &&
                    (terminal.Parent is not StackNode group || group.Leaves().All(tab => tab.Pane.Kind == PaneKind.Terminal)))
                    return terminal.Pane.Id;
            }
        }
        return null;
    }

    /// <summary>
    /// The keyboard/palette entry point for running scripts, for when there is no file manager to
    /// drag from. Selection is validated the same way a drop is: <c>.ps1</c> only.
    /// </summary>
    private async Task OpenScriptFileAsync()
    {
        var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Localization.Loc.T("Run PowerShell script", "运行 PowerShell 脚本"),
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType(Localization.Loc.T("PowerShell script", "PowerShell 脚本")) { Patterns = ["*.ps1"] },
            ],
        });

        var paths = picked
            .Select(item => item.TryGetLocalPath())
            .Where(path => !string.IsNullOrWhiteSpace(path) && ScriptLaunchSpec.IsRunnable(path))
            .Select(path => Path.GetFullPath(path!))
            .ToArray();

        if (paths.Length == 0)
        {
            _message = picked.Count == 0
                ? Localization.Loc.T("run script cancelled", "已取消运行脚本")
                : Localization.Loc.T("no .ps1 script selected", "没有选择 .ps1 脚本");
            UpdateStatus();
            return;
        }

        await AddScriptTabsAsync(paths);
    }

    /// <summary>Starts a restored script pane after the user explicitly asked for it.</summary>
    private async Task RunPendingScriptAsync(Pane pending)
    {
        if (!pending.Restore.Extras.TryGetValue(ScriptKeys.Path, out var path) || !File.Exists(path))
        {
            _message = Localization.Loc.T($"script not found: {path}", $"找不到脚本：{path}");
            UpdateStatus();
            return;
        }

        var replacement = new Pane(
            PaneId.New(),
            PaneKind.Terminal,
            pending.Title,
            pending.Restore with { TitleIsCustom = true });

        await ReplacePaneAsync(pending.Id, replacement,
            Localization.Loc.T("ran " + Path.GetFileName(path), "已运行 " + Path.GetFileName(path)));
    }

    /// <summary>
    /// Runs a saved script in a new tab. The catalog entry supplies arguments, working directory
    /// and shell preference; the run is recorded so the library can show last-run metadata.
    /// </summary>
    public async Task RunScriptByIdAsync(ScriptId id, CancellationToken cancellationToken = default)
    {
        if (_scripts is null)
        {
            _message = Localization.Loc.T("the script library is unavailable in this window", "脚本库在此窗口中不可用");
            UpdateStatus();
            return;
        }

        var entry = _scripts.Current.Find(id);
        if (entry is null)
        {
            _message = Localization.Loc.T($"script '{id}' was not found", $"找不到脚本“{id}”");
            UpdateStatus();
            return;
        }

        await _scripts.MarkRunAsync(id, cancellationToken);
        await AddTabAsync(ScriptPaneFactory.Create(entry),
            Localization.Loc.T("ran " + entry.Name, "已运行 " + entry.Name), _tree.GetPane(_tree.Focused)?.Id);
    }

    /// <summary>
    /// Short run-state label for a pane's tab badge: "running" while alive, "exit N" after it
    /// finishes, or null for panes with no process. The value is UI-only and never persisted.
    /// </summary>
    private string? BadgeFor(PaneId paneId)
    {
        if (!_runtimes.TryGetValue(paneId, out var runtime)) return null;
        if (runtime is not ITerminalRunControl runnable) return null;
        if (runnable.IsRunning) return "running";
        return runnable.LastExitCode is { } code
            ? code == 0 ? "exit 0" : $"exit {code}"
            : null;
    }

    private async Task StopFocusedScriptAsync()
    {
        var pane = _tree.GetPane(_tree.Focused);
        if (pane is null)
        {
            _message = Localization.Loc.T("no focused pane to stop", "没有可停止的窗格");
            UpdateStatus();
            return;
        }
        if (!_runtimes.TryGetValue(pane.Id, out var runtime) || runtime is not ITerminalRunControl runnable)
        {
            _message = Localization.Loc.T("the focused pane has no runnable process", "当前窗格没有可运行的进程");
            UpdateStatus();
            return;
        }
        if (!runnable.IsRunning)
        {
            _message = Localization.Loc.T($"'{pane.Title}' is not running", $"“{pane.Title}”未在运行");
            UpdateStatus();
            return;
        }

        _message = Localization.Loc.T($"stopping '{pane.Title}'…", $"正在停止“{pane.Title}”…");
        UpdateStatus();
        // StopAsync sends Ctrl+C first and only escalates to a kill if it is ignored. The exit
        // event then refreshes the badge and overwrites this message with the real result.
        await runnable.StopAsync(_shutdown.Token);
    }

    private async Task RestartFocusedScriptAsync()
    {
        var pane = _tree.GetPane(_tree.Focused);
        if (pane is null)
        {
            _message = Localization.Loc.T("no focused pane to restart", "没有可重启的窗格");
            UpdateStatus();
            return;
        }

        Pane replacement;
        if (pane.Restore.Extras.TryGetValue(ScriptKeys.Id, out var idText)
            && ScriptId.TryCreate(idText, out var scriptId)
            && _scripts?.Current.Find(scriptId) is { } entry)
        {
            // The library may have edited the entry's arguments/shell/cwd since this tab was
            // created, so rebuild from the current entry rather than replaying the saved args.
            await _scripts.MarkRunAsync(scriptId);
            replacement = ScriptPaneFactory.Create(entry);
        }
        else
        {
            // No catalog entry (ordinary terminal, or a script removed from the library): replay
            // whatever is configured in this pane, keeping its custom title and tab position.
            replacement = new Pane(PaneId.New(), pane.Kind, pane.Title,
                pane.Restore with { TitleIsCustom = true });
        }

        await ReplacePaneAsync(pane.Id, replacement, "restarted " + pane.Title);
    }

    /// <summary>
    /// Runs a script from the library via the run dialog, so the user can tune arguments, working
    /// directory, shell and policy for this one run without editing the saved entry. Cancelling the
    /// dialog is a no-op.
    /// </summary>
    private async Task RunScriptWithOptionsAsync(ScriptId id)
    {
        if (_scripts is null)
        {
            _message = Localization.Loc.T("the script library is unavailable in this window", "脚本库在此窗口中不可用");
            UpdateStatus();
            return;
        }

        var entry = _scripts.Current.Find(id);
        if (entry is null)
        {
            _message = Localization.Loc.T($"script '{id}' was not found", $"找不到脚本“{id}”");
            UpdateStatus();
            return;
        }

        var chosen = await ScriptRunDialog.ShowAsync(this, entry);
        if (chosen is null) return;

        await _scripts.MarkRunAsync(id);
        await AddTabAsync(ScriptPaneFactory.Create(chosen),
            Localization.Loc.T("ran " + chosen.Name, "已运行 " + chosen.Name), _tree.GetPane(_tree.Focused)?.Id);
    }

    private void OpenScripts()
    {
        if (_scripts is null) return;

        if (_scriptsWindow is { } open)
        {
            open.Activate();
            return;
        }

        var window = new ScriptsWindow(
            _scripts,
            runAsync: id => RunScriptWithOptionsAsync(id),
            editPath: EditScriptPath,
            revealPath: RevealScriptPath,
            pickFilesAsync: PickScriptFilesAsync);
        window.Closed += (_, _) => _scriptsWindow = null;
        _scriptsWindow = window;
        window.Show(this);
    }

    private static void EditScriptPath(string path)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { /* no associated editor: leave it to the user */ }
    }

    private static void RevealScriptPath(string path)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                ArgumentList = { "/select,\"" + path + "\"" },
                UseShellExecute = true,
            });
        }
        catch (System.ComponentModel.Win32Exception) { }
    }

    private async Task<IReadOnlyList<string>> PickScriptFilesAsync()
    {
        var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Localization.Loc.T("Add PowerShell scripts", "添加 PowerShell 脚本"),
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType(Localization.Loc.T("PowerShell script", "PowerShell 脚本")) { Patterns = ["*.ps1"] }],
        });

        return picked
            .Select(item => item.TryGetLocalPath())
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => Path.GetFullPath(path!))
            .ToArray();
    }

    private Task OpenTerminalHereAsync()
    {
        if (_runtimes.TryGetValue(_tree.Focused, out var runtime)) return OpenTerminalHereAsync(runtime);
        _message = Localization.Loc.T("the focused pane is unavailable", "当前窗格不可用");
        UpdateStatus();
        throw new InvalidOperationException(_message);
    }

    private async Task OpenTerminalHereAsync(IPaneRuntime source)
    {
        if (source is not ITerminalHandoffRuntime { TerminalHandoffDirectory: { Length: > 0 } directory })
        {
            _message = Localization.Loc.T("the focused pane is not a file browser", "当前窗格不是文件浏览器");
            UpdateStatus();
            throw new InvalidOperationException(_message);
        }
        if (!Directory.Exists(directory))
        {
            _message = Localization.Loc.T(
                $"cannot open a terminal because the directory is unavailable: {directory}",
                $"无法打开终端，因为该目录不可用：{directory}");
            UpdateStatus();
            throw new InvalidOperationException(_message);
        }

        await AddTabAsync(
            NewTerminalPane(TerminalProfiles.Cmd, directory),
            Localization.Loc.T("opened terminal at " + directory, "已在以下位置打开终端：" + directory),
            source.PaneId);
    }

    private void CycleTab(int delta)
    {
        var moved = _tree.CycleTab(delta);
        _message = moved ? "" : Localization.Loc.T("this pane is not in a tab group", "此窗格不在标签组中");
        Relayout();

        // Changing tab did not give the keyboard to the pane that came forward — it did not focus
        // anything at all — so `Ctrl+Shift+P n` left the next keystroke going to the tab you had left.
        if (moved) FocusActivePaneAfterLayout();
    }

    private void MoveFocus(FocusDirection direction)
    {
        var moved = _tree.MoveFocus(direction);
        _message = moved
            ? ""
            : Localization.Loc.T("no pane " + direction.ToString().ToLowerInvariant(), "该方向没有窗格");
        Relayout();
        if (moved) FocusActivePaneAfterLayout();
    }

    private void ResizeFocused(FocusDirection direction)
    {
        var leaf = _tree.Find(_tree.Focused);
        var expected = direction is FocusDirection.Left or FocusDirection.Right
            ? SplitDirection.Columns
            : SplitDirection.Rows;

        if (leaf?.Parent is not SplitNode split || split.Direction != expected)
        {
            _message = Localization.Loc.T("no matching divider beside this pane", "此窗格旁没有匹配的分隔条");
            UpdateStatus();
            return;
        }

        var delta = direction is FocusDirection.Right or FocusDirection.Down ? 0.05 : -0.05;
        _message = _tree.Resize(_tree.Focused, delta)
            ? Localization.Loc.T("resized", "已调整大小")
            : Localization.Loc.T("divider is at its limit", "分隔条已到极限");
        Relayout();
    }

    private async Task CloseFocusedAsync()
    {
        if (_paneCloseInProgress || _shutdownStarted)
        {
            _message = Localization.Loc.T("a pane is already closing", "已有窗格正在关闭");
            UpdateStatus();
            return;
        }
        if (_tree.Panes.Count() == 1) { _message = Localization.Loc.T("cannot close the last pane", "无法关闭最后一个窗格"); UpdateStatus(); return; }

        // Before the runtime is asked to close: a pinned pane must not get as far as being told to
        // shut down and then be kept, which would leave a dead program in a live pane.
        if (PaneOf(_tree.Focused) is { IsPinned: true } pinned)
        {
            _message = Localization.Loc.T($"“{pinned.Title}” is pinned — unpin it to close it",
                $"“{pinned.Title}”已固定 — 取消固定后才能关闭");
            UpdateStatus();
            return;
        }

        var id = _tree.Focused;
        _paneCloseInProgress = true;
        try
        {
            if (!await ConfirmTerminalCloseAsync([id], Localization.Loc.T("Close this tab?", "关闭此标签？"),
                    Localization.Loc.T("Close tab", "关闭标签"))) return;
            // The process check yields to input; the pane may have been pinned in that time.
            if (PaneOf(id) is { IsPinned: true })
            {
                _message = Localization.Loc.T("tab is pinned — unpin it to close it", "标签已固定 — 取消固定后才能关闭");
                UpdateStatus();
                return;
            }
            if (_runtimes.TryGetValue(id, out var runtime))
            {
                _message = Localization.Loc.T("closing pane safely…", "正在安全关闭窗格…");
                UpdateStatus();
                var result = await runtime.CloseAsync(PaneCloseReason.PaneRemoved);
                if (!result.Succeeded)
                {
                    _message = Localization.Loc.T("pane stayed open: ", "窗格保持打开：") + result.Message;
                    UpdateStatus();
                    return;
                }
            }

            if (!_tree.Close(id)) { _message = Localization.Loc.T("cannot close the last pane", "无法关闭最后一个窗格"); UpdateStatus(); return; }
            await RemoveRuntimeAsync(id);

            _message = Localization.Loc.T("closed", "已关闭");
            Relayout();
        }
        finally
        {
            _paneCloseInProgress = false;
        }
    }

    internal async Task OpenLaunchDirectoryAsync(string directory)
    {
        var fullPath = Path.GetFullPath(directory);
        if (!Directory.Exists(fullPath))
            throw new DirectoryNotFoundException(Localization.Loc.T("Cannot open CMD because the launch folder is unavailable: ",
                "无法打开 CMD，启动目录不可用：") + fullPath);
        await _startupReady.Task.WaitAsync(_shutdown.Token);
        if (_shutdownStarted) throw new InvalidOperationException(Localization.Loc.T(
            "WinMux is closing; the terminal was not opened.", "WinMux 正在关闭，终端未打开。"));
        await AddTabAsync(NewTerminalPane(TerminalProfiles.Cmd, fullPath),
            Localization.Loc.T("opened CMD at " + fullPath, "已在以下位置打开 CMD：" + fullPath));
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        FocusActivePaneAfterLayout();
    }

    /// <summary>检查需保护的终端，并用当前界面语言提示关闭后果。</summary>
    private async Task<bool> ConfirmTerminalCloseAsync(
        IEnumerable<PaneId> panes, string title, string acceptLabel)
    {
        if (!Settings.ShellSettings.Current.ConfirmBeforeClosingPanes) return true;
        var terminals = panes.Distinct()
            .Select(id => (Id: id, ProcessId: (_runtimes.GetValueOrDefault(id)?.View as TerminalPaneControl)?.ProcessId))
            .Where(item => item.ProcessId is not null)
            .Select(item => (item.Id, ProcessId: item.ProcessId!.Value))
            .ToArray();
        if (terminals.Length == 0) return true;

        // Toolhelp/process image inspection can take hundreds of milliseconds. The fresh close
        // check belongs on a worker, never on the input/render thread or the output hot path.
        var results = await Task.Run(() => TerminalCloseProtection.Inspect(
            terminals.Select(item => item.ProcessId), PlatformServices.Processes));
        var protectedPanes = terminals.Where(item => results[item.ProcessId].RequiresConfirmation).ToArray();
        if (protectedPanes.Length == 0) return true;
        var details = string.Join(Environment.NewLine, protectedPanes.Select(item =>
            $"• {PaneOf(item.Id)?.Title ?? Localization.Loc.T("Terminal", "终端")}: {results[item.ProcessId].Description}"));
        var confirmed = await NoticeWindow.ConfirmAsync(this, title,
            Localization.Loc.T("Closing will end these terminal sessions and may interrupt their work.",
                "关闭后，这些终端会话将结束，正在运行的任务可能会中断。") +
            Environment.NewLine + Environment.NewLine + details, acceptLabel);
        if (!confirmed)
        {
            _message = Localization.Loc.T("close cancelled", "已取消关闭");
            UpdateStatus();
        }
        return confirmed;
    }

    /// <summary>
    /// The saved connections of every tool on this machine (ADR 0025).
    ///
    /// Reading is done here rather than in the window so that a slow or unreadable source is the
    /// shell's problem and not a dialog that opens empty: six readers that nothing could open would
    /// be a capability with no interface, and one that opens and shows nothing is barely better.
    /// </summary>
    /// <param name="into">
    /// An empty pane that asked for this, which the chosen connection replaces. Null when it came
    /// from the toolbar, where there is no pane to replace and a new one is right.
    /// </param>
    private async Task ShowConnectionsAsync(PaneId? into = null)
    {
        var catalogue = Connections.ConnectionCatalog.Standard(PlatformServices.Registry, PlatformServices.Unprotect);
        var results = await Task.Run(catalogue.Read);

        if (results.Count == 0)
        {
            await new NoticeWindow(
                Localization.Loc.T("Saved connections", "已保存的连接"),
                Localization.Loc.T("No saved connections were found. WinMux looks for PuTTY, WinSCP, FileZilla, " +
                    "MobaXterm and mRemoteNG where each of them normally keeps its sessions.",
                    "未找到已保存的连接。WinMux 会在 PuTTY、WinSCP、FileZilla、MobaXterm 和 mRemoteNG 的常用会话目录中查找。"))
                .ShowDialog(this);
            return;
        }

        var dialog = new ConnectionsWindow(results, PlatformServices.Credentials);
        await dialog.ShowDialog(this);

        // Imported first: a connection the user both imported and opened should be opened from the
        // profile they now own rather than from the foreign file.
        if (dialog.Imported.Count > 0)
        {
            // Anything already carrying the same id is left alone rather than duplicated, so
            // importing the same folder twice adds nothing the second time.
            var known = Settings.ShellProfiles.All.Select(profile => profile.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var fresh = dialog.Imported.Where(profile => known.Add(profile.Id)).ToArray();

            var error = Settings.ShellProfiles.Replace([.. Settings.ShellProfiles.All, .. fresh]);
            ShowMessage(
                error ?? (fresh.Length == 0
                    ? "those connections were already imported"
                    : $"imported {fresh.Length} connection(s)"),
                error is null ? StatusMessageKind.Info : StatusMessageKind.Error);
        }

        if (dialog.Chosen is not { } profile) return;

        // Opened *in* the empty pane that asked, rather than beside it. An empty pane is a pane
        // waiting to be told what it is, and every other thing it offers replaces it in place.
        if (into is { } pane && _tree.GetPane(pane) is { Kind.Value: "empty" })
        {
            await ReplacePaneAsync(pane, ProfilePaneFactory.Create(profile, null), "opened " + profile.Name);
            return;
        }

        await OpenProfileAsync(profile, split: false);
    }

    private async Task ShowSettingsAsync()
    {
        var dialog = new SettingsWindow(
            Settings.ShellSettings.Current,
            Settings.ShellProfiles.All,
            _session.SessionPath,
            Settings.ShellSettings.Path,
            Settings.ShellProfiles.Path);

        await dialog.ShowDialog(this);

        if (dialog.Result is { } chosen)
        {
            var problems = new List<string>();
            var previousLanguage = Settings.ShellSettings.Current.Language;
            if (dialog.Profiles is { } editedProfiles &&
                Settings.ShellProfiles.Replace(editedProfiles) is { } profileError)
            {
                problems.Add(profileError);
            }
            if (Settings.ShellSettings.Update(chosen) is { } settingsError) problems.Add(settingsError);

            // The shell builds its controls once, so a language change cannot re-label what is
            // already on screen. Saying so is better than a save that appears to have done nothing.
            if (chosen.Language != previousLanguage)
            {
                problems.Add(Localization.Loc.T(
                    "language changed - restart WinMux to apply it to the whole interface",
                    "语言已更改 - 重启 WinMux 后在整个界面生效"));
            }

            _message = problems.Count == 0
                ? Localization.Loc.T("settings saved", "设置已保存")
                : string.Join("; ", problems);
            UpdateStatus();
        }

        // The cwd page is its own dialog, and stacking modals on top of each other is how people
        // lose track of which one they are answering.
        if (dialog.OpenCwdReporting) await ShowCwdIntegrationAsync(onlyIfUnseen: false);
    }

    /// <summary>
    /// Open a saved layout, replacing the one on screen.
    ///
    /// Destructive by nature — the panes you are looking at have to close first — so it asks, and
    /// it validates the file **before** touching anything live. A file that will not parse leaves
    /// the current session exactly as it was.
    ///
    /// Foreign applications are detached rather than killed, the same as at shutdown: they were
    /// adopted, and adopting something is not a licence to close it.
    /// </summary>
    private async Task OpenSessionAsync()
    {
        var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Localization.Loc.T("Open session", "打开会话"),
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType(Localization.Loc.T("WinMux session", "WinMux 会话")) { Patterns = ["*.toml"] },
            ],
        });

        if (picked.Count == 0)
        {
            _message = Localization.Loc.T("open cancelled", "已取消打开");
            UpdateStatus();
            return;
        }

        var path = picked[0].TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(path))
        {
            _message = Localization.Loc.T("that location is not a file WinMux can read",
                "该位置不是 WinMux 可以读取的文件");
            UpdateStatus();
            return;
        }

        // Read and validate first. SessionFile.Load quarantines and refuses a malformed file rather
        // than starting empty (ADR 0006), and there is no reason to close a single pane until the
        // replacement is known to be good.
        SessionSnapshot snapshot;
        try
        {
            snapshot = SessionFile.Load(path);
        }
        catch (Exception ex) when (ex is SessionFormatException or IOException or UnauthorizedAccessException)
        {
            _message = Localization.Loc.T("could not open that session: ", "无法打开该会话：") + ex.Message;
            UpdateStatus();
            return;
        }

        if (_session.WindowCount > 1)
        {
            _message = Localization.Loc.T(
                "close the other WinMux windows first; opening a session replaces all of them",
                "请先关闭其他 WinMux 窗口；打开会话会替换所有这些窗口");
            UpdateStatus();
            return;
        }

        var extra = snapshot.Windows.Count > 1
            ? Environment.NewLine + Environment.NewLine +
              Localization.Loc.T($"That session has {snapshot.Windows.Count} windows. Only the first is opened here; " +
                  "the rest stay in the file until you save.",
                  $"此会话有 {snapshot.Windows.Count} 个窗口。此处只打开第一个窗口，其余窗口会保留在文件中，直到你再次保存。")
            : string.Empty;

        var confirmed = !Settings.ShellSettings.Current.ConfirmBeforeClosingPanes || await NoticeWindow.ConfirmAsync(
            this,
            Localization.Loc.T("Open this session?", "打开此会话？"),
            Localization.Loc.T($"The {_tree.Panes.Count()} pane(s) in this window will be closed first. Terminals end; " +
                "foreign applications are detached and keep running.",
                $"此窗口中的 {_tree.Panes.Count()} 个窗格将先关闭。终端会话将结束，外部应用将分离并继续运行。") + extra,
            Localization.Loc.T("Open session", "打开会话"));
        if (!confirmed)
        {
            _message = Localization.Loc.T("open cancelled", "已取消打开");
            UpdateStatus();
            return;
        }

        await ReplaceSessionAsync(snapshot, path);
    }

    private async Task ReplaceSessionAsync(SessionSnapshot snapshot, string path)
    {
        _cwdCaptureTimer.Stop();
        _message = Localization.Loc.T("closing panes safely…", "正在安全关闭窗格…");
        UpdateStatus();

        var runtimes = _runtimes.Values.ToArray();
        var results = await Task.WhenAll(
            runtimes.Select(runtime => CloseRuntimeSafelyAsync(runtime, PaneCloseReason.ShellShutdown)));

        if (results.FirstOrDefault(result => !result.Succeeded) is { } failed)
        {
            _cwdCaptureTimer.Start();
            _message = Localization.Loc.T("kept the current session because a pane could not close safely: ",
                "保留了当前会话，因为有窗格无法安全关闭：") + failed.Message;
            UpdateStatus();
            return;
        }

        foreach (var runtime in runtimes)
        {
            _canvas.Children.Remove(runtime.View);
            await runtime.DisposeAsync();
        }
        _runtimes.Clear();

        // Point the autosaver at the new file before the first save, and without writing the old
        // layout into it.
        var switched = await _session.SwitchFileAsync(path);
        if (!switched.Succeeded)
        {
            _message = Localization.Loc.T("could not switch session file: ", "无法切换会话文件：") + switched.Error?.Message;
            UpdateStatus();
        }

        var window = snapshot.Windows[0];
        _tree = SessionMapper.FromSnapshot(window);
        Title = ProductIdentity.WindowTitle(window.Title);

        await StartPanesAsync();
        _cwdCaptureTimer.Start();
        _message = Localization.Loc.T("opened " + _session.SessionPath, "已打开 " + _session.SessionPath);
        UpdateStatus();
    }

    /// <summary>
    /// Save the layout to a file the user picks, and keep working there afterwards — Save As, not
    /// "export a copy". The controller moves the autosaver with it.
    /// </summary>
    private async Task SaveSessionAsAsync()
    {
        var suggested = Path.GetFileName(_session.SessionPath);
        var startIn = Path.GetDirectoryName(_session.SessionPath);

        var picked = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Localization.Loc.T("Save session as", "会话另存为"),
            SuggestedFileName = string.IsNullOrWhiteSpace(suggested) ? "session.toml" : suggested,
            DefaultExtension = "toml",
            ShowOverwritePrompt = true,
            FileTypeChoices =
            [
                new FilePickerFileType(Localization.Loc.T("WinMux session", "WinMux 会话")) { Patterns = ["*.toml"] },
            ],
            SuggestedStartLocation = string.IsNullOrWhiteSpace(startIn)
                ? null
                : await StorageProvider.TryGetFolderFromPathAsync(startIn),
        });

        if (picked is null)
        {
            _message = Localization.Loc.T("save as cancelled", "已取消另存为");
            UpdateStatus();
            return;
        }

        var path = picked.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(path))
        {
            _message = Localization.Loc.T("that location is not a file WinMux can write to",
                "该位置不是 WinMux 可以写入的文件");
            UpdateStatus();
            return;
        }

        RefreshPaneRestoreStates();
        var result = await _session.SaveAsAsync(path);
        _message = result.Succeeded
            ? Localization.Loc.T("session is now " + _session.SessionPath, "当前会话已改为 " + _session.SessionPath)
            : Localization.Loc.T("could not save as: ", "无法另存为：") + result.Error?.Message;
        UpdateStatus();
    }

    private async Task SaveSessionAsync()
    {
        RefreshPaneRestoreStates();
        var result = await _session.SaveNowAsync();
        if (result.Succeeded)
        {
            _message = Localization.Loc.T("wrote " + _session.SessionPath, "已写入 " + _session.SessionPath);
        }
        else
        {
            _message = Localization.Loc.T("could not write session: ", "无法写入会话：") + result.Error?.Message;
        }
        UpdateStatus();
    }

    internal WindowSnapshot CaptureSnapshot()
    {
        RefreshPaneRestoreStates();
        var savedTitle = Title is null || Title == ProductIdentity.DisplayName
            ? ProductIdentity.DefaultWindowTitle
            : Title;
        var snapshot = SessionMapper.ToSnapshot(_tree, savedTitle);
        var width = Math.Max(1, (int)Math.Round(Bounds.Width > 0 ? Bounds.Width : Width));
        var height = Math.Max(1, (int)Math.Round(Bounds.Height > 0 ? Bounds.Height : Height));
        return snapshot with { Bounds = new CoreRect(Position.X, Position.Y, width, height) };
    }

    internal async Task ShowCwdIntegrationAsync(bool onlyIfUnseen)
    {
        try
        {
            var installer = new ProfileInstaller();
            var report = installer.Inspect();
            var unseen = CwdIntegrationOnboarding.Unseen(report);
            if (onlyIfUnseen && unseen.Count == 0) return;

            var dialog = new CwdIntegrationWindow(installer, report);
            await dialog.ShowDialog(this);
            CwdIntegrationOnboarding.MarkSeen(onlyIfUnseen ? unseen : report.Shells.Select(status => status.Shell));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            _message = Localization.Loc.T("cwd reporting setup is unavailable: ", "工作目录上报设置不可用：") + ex.Message;
            UpdateStatus();
        }
    }

    /// <summary>How many panes this window holds, for the restore notice.</summary>
    internal int PaneCount => _tree.Panes.Count();

    internal void ShowMessage(string message, StatusMessageKind kind = StatusMessageKind.Info)
    {
        _message = message;
        _messageKind = kind;
        UpdateStatus();
    }

    private void Shutdown(WindowClosingEventArgs e)
    {
        if (_shutdownComplete) return;
        e.Cancel = true;
        if (_shutdownStarted || _paneCloseInProgress) return;
        _shutdownStarted = true;
        _ = BeginShutdownAsync();
    }

    private async Task BeginShutdownAsync()
    {
        try
        {
            if (!_closingForUpdate && !await ConfirmTerminalCloseAsync(_tree.Panes.Select(pane => pane.Id),
                    Localization.Loc.T("Close WinMux?", "关闭 WinMux？"),
                    Localization.Loc.T("Close WinMux", "关闭 WinMux")))
            {
                _shutdownStarted = false;
                return;
            }
        }
        catch (Exception ex)
        {
            _shutdownStarted = false;
            _message = Localization.Loc.T("WinMux stayed open because close confirmation failed: ",
                "WinMux 保持打开，因为关闭确认失败：") + ex.Message;
            UpdateStatus();
            return;
        }
        _cwdCaptureTimer.Stop();
        RefreshPaneRestoreStates();
        var saved = await _session.PrepareWindowClosingAsync(this);
        if (!saved.Succeeded)
        {
            _shutdownStarted = false;
            _cwdCaptureTimer.Start();
            _message = Localization.Loc.T("WinMux stayed open because the session could not be saved: ",
                "WinMux 保持打开，因为会话无法保存：") + saved.Error?.Message;
            UpdateStatus();
            return;
        }

        _message = Localization.Loc.T("detaching foreign applications safely…", "正在安全分离外部应用程序…");
        UpdateStatus();
        await CompleteShutdownAsync();
    }

    private async Task CompleteShutdownAsync()
    {
        try
        {
            var attempts = _runtimes.Values
                .Select(runtime => (Runtime: runtime, Task: CloseRuntimeSafelyAsync(runtime, PaneCloseReason.ShellShutdown)))
                .ToArray();
            var closeResults = await Task.WhenAll(attempts.Select(attempt => attempt.Task));
            var failed = closeResults.FirstOrDefault(result => !result.Succeeded);
            if (failed is not null)
            {
                var removed = 0;
                for (var index = 0; index < attempts.Length; index++)
                {
                    if (!closeResults[index].Succeeded || closeResults[index].CanContinueIfWindowStaysOpen) continue;
                    var runtime = attempts[index].Runtime;
                    _tree.Close(runtime.PaneId);
                    await RemoveRuntimeAsync(runtime.PaneId);
                    removed++;
                }

                _shutdownStarted = false;
                _cwdCaptureTimer.Start();
                _message = Localization.Loc.T("WinMux stayed open because a pane could not close safely: ",
                               "WinMux 保持打开，因为有窗格无法安全关闭：") + failed.Message +
                           (removed > 0
                               ? Localization.Loc.T($"; {removed} detached pane(s) were removed from this window",
                                   $"；已从该窗口移除 {removed} 个已分离的窗格")
                               : string.Empty) +
                           // The installer is waiting for WinMux to exit and gives up, changing
                           // nothing, after five minutes. Say so, or the update looks lost.
                           (_closingForUpdate
                               ? Localization.Loc.T(
                                   ". The update is waiting for WinMux to close — close that pane, then WinMux",
                                   "。更新正在等待 WinMux 关闭 — 请关闭该窗格，然后关闭 WinMux")
                               : string.Empty);
                Relayout();
                return;
            }

            _session.CompleteWindowClosing(this);
            _shutdown.Cancel();

            foreach (var runtime in _runtimes.Values.ToArray())
                await runtime.DisposeAsync();
            _runtimes.Clear();
            _foreignProvider.Dispose();
            _shutdownComplete = true;
            // Always leave the original Closing event before asking Avalonia to close again.
            Dispatcher.UIThread.Post(Close);
        }
        catch (Exception ex)
        {
            _shutdownStarted = false;
            _cwdCaptureTimer.Start();
            _message = Localization.Loc.T("WinMux stayed open because safe detach failed: ",
                "WinMux 保持打开，因为安全分离失败：") + ex.Message;
            UpdateStatus();
        }
    }

    private static async Task<PaneCloseResult> CloseRuntimeSafelyAsync(
        IPaneRuntime runtime,
        PaneCloseReason reason)
    {
        try
        {
            return await runtime.CloseAsync(reason);
        }
        catch (Exception ex)
        {
            return PaneCloseResult.Failure(ex.Message);
        }
    }

    private async Task RemoveRuntimeAsync(PaneId paneId)
    {
        if (!_runtimes.Remove(paneId, out var runtime)) return;
        _canvas.Children.Remove(runtime.View);
        await runtime.DisposeAsync();
    }

    private void RefreshPaneRestoreStates()
    {
        foreach (var pane in _tree.Panes)
        {
            if (!_runtimes.TryGetValue(pane.Id, out var runtime)) continue;
            runtime.RefreshRestoreState();
            var custom = pane.Restore.TitleIsCustom ? pane.Title : null;
            pane.Restore = runtime.CaptureRestoreDescriptor();
            if (custom is not null)
            {
                pane.Title = custom;
                pane.Restore = pane.Restore with { Title = custom, TitleIsCustom = true };
            }
            else if (!string.IsNullOrWhiteSpace(pane.Restore.Title))
            {
                pane.Title = pane.Restore.Title;
            }
        }
    }

    private void ClampRestoredGeometry()
    {
        var areas = Screens.All
            .OrderByDescending(screen => screen == Screens.Primary)
            .Select(screen => new CoreRect(
                screen.WorkingArea.X,
                screen.WorkingArea.Y,
                screen.WorkingArea.Width,
                screen.WorkingArea.Height))
            .ToArray();
        if (areas.Length == 0) return;

        var saved = new CoreRect(Position.X, Position.Y, (int)Math.Round(Width), (int)Math.Round(Height));
        var visible = WindowGeometry.ClampToVisibleArea(saved, areas);
        Position = new PixelPoint(visible.X, visible.Y);
        Width = visible.Width;
        Height = visible.Height;
    }
}
