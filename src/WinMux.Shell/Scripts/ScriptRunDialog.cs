using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using WinMux.Core.Scripts;
using WinMux.Shell.Chrome;
using WinMux.Shell.Localization;

namespace WinMux.Shell.Scripts;

/// <summary>
/// Confirms a script run and lets the user tune the per-run options: the raw argument line (with a
/// live tokenised preview so quoting mistakes are visible), the working directory, the shell and
/// the execution policy. The values are taken from the catalog entry but are not written back — a
/// change here affects only this run, so the library keeps its saved defaults.
/// </summary>
internal sealed class ScriptRunDialog : Window
{
    /// <summary>
    /// Show the dialog and return the entry to run, or null when the user cancels (Esc, close, or
    /// Cancel button).
    /// </summary>
    public static async Task<ScriptEntry?> ShowAsync(Window owner, ScriptEntry entry)
    {
        var dialog = new ScriptRunDialog(entry);
        await dialog.ShowDialog(owner);
        return dialog.Result;
    }

    /// <summary>The entry to run, or null when cancelled.</summary>
    public ScriptEntry? Result { get; private set; }

    private readonly ScriptEntry _entry;
    private readonly TextBox _argsRaw;
    private readonly WrapPanel _preview;
    private readonly TextBlock _previewCount;
    private readonly TextBox _cwd;
    private readonly TextBlock _uncWarning;
    private readonly ComboBox _shellBox;
    private readonly ComboBox _policyBox;

    private ScriptRunDialog(ScriptEntry entry)
    {
        _entry = entry;

        const double width = 560;
        const double sidePadding = 22;

        Title = Loc.T("Run " + entry.Name, "运行 " + entry.Name);
        Width = width;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Palette.DialogBrush;
        Chrome.AppIcon.Apply(this);

        var heading = new TextBlock
        {
            Text = Loc.T("Run " + entry.Name, "运行 " + entry.Name),
            FontSize = Palette.SubtitleSize,
            FontWeight = FontWeight.SemiBold,
            Foreground = Palette.TextBrush,
        };
        var pathLine = new TextBlock
        {
            Text = entry.Path,
            Foreground = Palette.MutedTextBrush,
            FontSize = Palette.CaptionSize,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        _argsRaw = new TextBox
        {
            Text = ScriptArgumentList.Format(entry.Arguments),
            PlaceholderText = Loc.T("arguments (leave empty for none)", "参数（留空表示无）"),
            CornerRadius = Palette.ControlRadius,
        };
        _preview = new WrapPanel { Orientation = Orientation.Horizontal };
        _previewCount = new TextBlock
        {
            Foreground = Palette.MutedTextBrush,
            FontSize = Palette.CaptionSize,
        };

        var defaultCwd = string.IsNullOrWhiteSpace(entry.WorkingDirectory)
            ? Path.GetDirectoryName(entry.Path) ?? string.Empty
            : entry.WorkingDirectory;
        _cwd = new TextBox
        {
            Text = defaultCwd,
            PlaceholderText = Loc.T("working directory (defaults to the script folder)",
                "工作目录（默认为脚本所在文件夹）"),
            CornerRadius = Palette.ControlRadius,
        };
        var browse = new Button
        {
            Content = Loc.T("Browse…", "浏览…"),
            Classes = { Chrome.Theme.DialogButton },
        };
        browse.Click += async (_, _) => await PickFolderAsync();

        var cwdRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,auto"),
        };
        Grid.SetColumn(_cwd, 0);
        Grid.SetColumn(browse, 1);
        cwdRow.Children.Add(_cwd);
        cwdRow.Children.Add(browse);

        _uncWarning = new TextBlock
        {
            Foreground = Palette.DangerBrush,
            FontSize = Palette.CaptionSize,
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false,
        };

        _shellBox = ShellBox(entry.Shell);
        _policyBox = PolicyBox(entry.ExecutionPolicy);

        _argsRaw.TextChanged += (_, _) => UpdatePreview();
        _cwd.TextChanged += (_, _) => UpdateUncWarning();

        var run = new Button
        {
            Content = Loc.T("Run", "运行"),
            IsDefault = true,
            Classes = { Chrome.Theme.DialogButton },
        };
        run.Click += (_, _) =>
        {
            Result = BuildEntry();
            Close();
        };

        var cancel = new Button
        {
            Content = Loc.T("Cancel", "取消"),
            IsCancel = true,
            Classes = { Chrome.Theme.DialogButton },
        };
        cancel.Click += (_, _) => Close();

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Children = { cancel, run },
        };

        var footer = new Border
        {
            Background = Palette.DialogFooterBrush,
            BorderBrush = Palette.EdgeBrush,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(20, 14),
            Child = actions,
        };

        var content = new StackPanel
        {
            Margin = new Thickness(sidePadding, 20, sidePadding, 20),
            Spacing = 12,
            MaxWidth = width - (2 * sidePadding),
            Children =
            {
                heading,
                pathLine,
                Label(Loc.T("Arguments", "参数")),
                _argsRaw,
                Label(Loc.T("Parsed arguments", "解析后的参数")),
                _previewCount,
                _preview,
                Label(Loc.T("Working directory", "工作目录")),
                cwdRow,
                _uncWarning,
                Label(Loc.T("Shell", "Shell")),
                _shellBox,
                Label(Loc.T("Execution policy", "执行策略")),
                _policyBox,
            },
        };

        var root = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        root.Children.Add(content);
        Content = root;

        UpdatePreview();
        UpdateUncWarning();

        Opened += (_, _) =>
        {
            if (Content is not Control body) return;
            body.Measure(new Size(ClientSize.Width, double.PositiveInfinity));
            var frame = Math.Max(0, Bounds.Height - ClientSize.Height);
            var needed = body.DesiredSize.Height + frame;
            if (needed > Bounds.Height) MinHeight = needed;
        };

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
        };
    }

    /// <summary>The entry with per-run edits applied. Never mutates the catalog entry.</summary>
    private ScriptEntry BuildEntry()
    {
        var arguments = ScriptArgumentList.Parse(_argsRaw.Text ?? string.Empty);
        var shell = (_shellBox.Text ?? string.Empty).Trim();
        if (shell.Length == 0) shell = "pwsh";
        var cwd = (_cwd.Text ?? string.Empty).Trim();

        return _entry with
        {
            Arguments = arguments.ToArray(),
            WorkingDirectory = cwd,
            Shell = shell,
            ExecutionPolicy = SelectedPolicy(),
        };
    }

    private ScriptExecutionPolicy SelectedPolicy() =>
        _policyBox.SelectedItem is ComboBoxItem item
            ? (ScriptExecutionPolicy)item.Tag!
            : ScriptExecutionPolicy.RemoteSigned;

    private void UpdatePreview()
    {
        IReadOnlyList<string> parsed;
        try { parsed = ScriptArgumentList.Parse(_argsRaw.Text ?? string.Empty); }
        catch { parsed = Array.Empty<string>(); }

        _preview.Children.Clear();
        _previewCount.Text = parsed.Count == 0
            ? Loc.T("(no arguments)", "（无参数）")
            : Loc.T($"{parsed.Count} argument{(parsed.Count == 1 ? string.Empty : "s")} — each chip is one token:",
                $"{parsed.Count} 个参数，每个标签是一个词元：");

        foreach (var argument in parsed)
        {
            _preview.Children.Add(new Border
            {
                Background = Palette.SurfaceBrush,
                BorderBrush = Palette.EdgeBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = Palette.ControlRadius,
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(0, 0, 6, 0),
                Child = new TextBlock
                {
                    Text = argument.Length == 0 ? Loc.T("⟨empty⟩", "⟨空⟩") : argument,
                    FontFamily = FontFamily.Parse("Consolas,Courier New,monospace"),
                    Foreground = Palette.TextBrush,
                },
            });
        }
    }

    /// <summary>
    /// Shows the UNC warning when the typed working directory is a <c>\\server\share</c> path.
    /// Advisory only — the user can still click Run; the warning just prevents a confusing
    /// "process failed to start" later.
    /// </summary>
    private void UpdateUncWarning()
    {
        var message = UncPathPolicy.DescribeWorkingDirectory(_cwd.Text);
        _uncWarning.Text = message ?? string.Empty;
        _uncWarning.IsVisible = message is not null;
    }

    private async Task PickFolderAsync()
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = Loc.T("Choose working directory", "选择工作目录"),
            AllowMultiple = false,
        });
        var folder = picked.FirstOrDefault();
        if (folder?.TryGetLocalPath() is { } path) _cwd.Text = path;
    }

    private static TextBlock Label(string text) => new()
    {
        Text = text,
        Foreground = Palette.MutedTextBrush,
        FontSize = Palette.CaptionSize,
        FontWeight = FontWeight.SemiBold,
    };

    private static ComboBox ShellBox(string current)
    {
        var box = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            CornerRadius = Palette.ControlRadius,
            IsEditable = true,
            ItemsSource = new[]
            {
                new ComboBoxItem { Content = "PowerShell 7 (pwsh)", Tag = "pwsh" },
                new ComboBoxItem { Content = "Windows PowerShell 5.1", Tag = "windows-powershell" },
            },
            Text = current,
        };
        return box;
    }

    private static ComboBox PolicyBox(ScriptExecutionPolicy current)
    {
        var options = Enum.GetValues<ScriptExecutionPolicy>()
            .Select(policy => (Label: policy.ToString(), Value: policy))
            .ToArray();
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
        box.SelectedIndex = Math.Max(0, Array.FindIndex(options, o => o.Value == current));
        return box;
    }
}
