using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using WinMux.Core.Scripts;
using WinMux.Shell.Chrome;
using WinMux.Shell.Localization;

namespace WinMux.Shell.Scripts;

/// <summary>
/// The script library: search, group, run, edit, reveal and remove saved <c>.ps1</c> scripts.
///
/// Modeless and single-instance per window (like the palette), so the user can queue several runs
/// without it closing. Built in code rather than XAML to follow the project's existing custom
/// control pattern and to avoid compiled-binding ceremony on a list that rebuilds on every change.
/// </summary>
internal sealed class ScriptsWindow : Window
{
    private readonly ScriptCatalogService _service;
    private readonly Func<ScriptId, Task> _runAsync;
    private readonly Action<string> _editPath;
    private readonly Action<string> _revealPath;
    private readonly Func<Task<IReadOnlyList<string>>> _pickFilesAsync;

    private readonly TextBox _search = new() { PlaceholderText = Loc.T("Search name, path or group…", "搜索名称、路径或分组…") };
    private readonly ItemsControl _list = new();
    private readonly TextBlock _empty = new()
    {
        Text = Loc.T("No saved scripts. Drag a .ps1 onto a pane, or use “Add file…”.",
            "没有已保存的脚本。将 .ps1 拖到窗格中，或使用“添加文件…”。"),
        Opacity = 0.7,
        Margin = new Thickness(16),
    };

    public ScriptsWindow(
        ScriptCatalogService service,
        Func<ScriptId, Task> runAsync,
        Action<string> editPath,
        Action<string> revealPath,
        Func<Task<IReadOnlyList<string>>> pickFilesAsync)
    {
        _service = service;
        _runAsync = runAsync;
        _editPath = editPath;
        _revealPath = revealPath;
        _pickFilesAsync = pickFilesAsync;

        Title = Loc.T("Scripts", "脚本");
        Width = 760;
        Height = 580;
        MinWidth = 420;
        MinHeight = 320;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Palette.DialogBrush;
        AppIcon.Apply(this);

        var addButton = new Button { Content = Loc.T("Add file…", "添加文件…"), HorizontalAlignment = HorizontalAlignment.Right };
        AutomationProperties.SetName(addButton, "Add script file");
        addButton.Click += (_, _) => Run(AddFilesAsync());

        var toolbar = new DockPanel { Margin = new Thickness(Palette.GapMedium) };
        toolbar.Children.Add(new DockPanel
        {
            Children =
            {
                new TextBlock
                {
                    Text = Loc.T("Scripts", "脚本"),
                    FontWeight = FontWeight.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            },
        });
        DockPanel.SetDock(_search, Dock.Left);
        var searchHost = new Panel { Children = { _search } };
        var topRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,auto"),
            Children = { _search, addButton },
        };
        Grid.SetColumn(addButton, 1);

        var panel = new DockPanel();
        panel.Children.Add(topRow);
        DockPanel.SetDock(topRow, Dock.Top);
        panel.Children.Add(new ScrollViewer { Content = _list, Padding = new Thickness(0, 0, 0, 8) });
        Content = panel;

        _search.TextChanged += (_, _) => Refresh();
        _service.Changed += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(Refresh);
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
        };

        Refresh();
    }

    private async Task AddFilesAsync()
    {
        var picked = await _pickFilesAsync();
        var imported = 0;
        foreach (var path in picked)
        {
            try
            {
                await _service.ImportAsync(path);
                imported++;
            }
            catch (ArgumentException)
            {
                // The picker filters to .ps1, but a race could remove the file; skip it.
            }
        }
        // ImportAsync publishes Changed, which refreshes the list. Nothing else to do here.
    }

    private void Refresh()
    {
        var entries = _service.Current.Search(_search.Text).ToArray();
        var rows = new List<Control>(entries.Length);
        foreach (var entry in entries)
            rows.Add(BuildRow(entry));

        _list.ItemsSource = rows;
        _empty.IsVisible = rows.Count == 0;
        if (_empty.IsVisible && _list.Parent is Panel host && !host.Children.Contains(_empty))
        {
            _list.ItemsSource = null;
            host.Children.Add(_empty);
        }
    }

    private Control BuildRow(ScriptEntry entry)
    {
        var exists = File.Exists(entry.Path);
        var run = new Button { Content = Loc.T("Run", "运行"), MinWidth = 56, IsEnabled = exists };
        AutomationProperties.SetName(run, $"Run {entry.Name}");
        run.Click += (_, _) => Run(_runAsync(entry.Id));

        var edit = new Button { Content = Loc.T("Edit", "编辑"), MinWidth = 52 };
        AutomationProperties.SetName(edit, $"Edit {entry.Name}");
        edit.Click += (_, _) => _editPath(entry.Path);

        var reveal = new Button { Content = Loc.T("Reveal", "打开所在位置"), MinWidth = 60 };
        AutomationProperties.SetName(reveal, $"Reveal {entry.Name}");
        reveal.Click += (_, _) => _revealPath(entry.Path);

        var remove = new Button { Content = Loc.T("Remove", "删除"), MinWidth = 70 };
        AutomationProperties.SetName(remove, $"Remove {entry.Name}");
        remove.Click += async (_, _) =>
        {
            await _service.RemoveAsync(entry.Id);
        };

        var meta = entry.LastRunAt is { } at
            ? Loc.T($"run {entry.RunCount}x · last {at:yyyy-MM-dd HH:mm}",
                $"已运行 {entry.RunCount} 次 · 最近 {at:yyyy-MM-dd HH:mm}") +
              (string.IsNullOrWhiteSpace(entry.Group) ? "" : $" · {entry.Group}")
            : Loc.T($"{entry.RunCount} runs", $"已运行 {entry.RunCount} 次") +
              (string.IsNullOrWhiteSpace(entry.Group) ? "" : $" · {entry.Group}");

        var panel = new Border
        {
            Margin = new Thickness(Palette.GapMedium, 2, Palette.GapMedium, 2),
            Padding = new Thickness(Palette.GapMedium),
            Background = Palette.SurfaceBrush,
            CornerRadius = new CornerRadius(4),
            Child = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,auto"),
                Children =
                {
                    new StackPanel
                    {
                        Children =
                        {
                            new TextBlock { Text = entry.Name, FontWeight = FontWeight.SemiBold },
                            new TextBlock { Text = entry.Path, Opacity = 0.75, TextWrapping = TextWrapping.Wrap },
                            new TextBlock
                            {
                                Text = exists ? meta : Loc.T($"file not found: {entry.Path}", $"找不到文件：{entry.Path}"),
                                Opacity = 0.55,
                                Foreground = exists ? Palette.MutedTextBrush : Palette.DangerBrush,
                            },
                        },
                    },
                    new WrapPanel
                    {
                        Children = { run, edit, reveal, remove },
                        HorizontalAlignment = HorizontalAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Center,
                    },
                },
            },
        };
        Grid.SetColumn(((Grid)panel.Child).Children[1], 1);
        return panel;
    }

    private static void Run(Task task)
    {
        _ = task.ContinueWith(t =>
        {
            if (t.Exception is { } ex) Debug.WriteLine($"script library action failed: {ex}");
        }, TaskContinuationOptions.OnlyOnFaulted);
    }
}
