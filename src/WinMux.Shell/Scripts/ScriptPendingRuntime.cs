using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using WinMux.Core.Model;
using WinMux.Core.Scripts;
using WinMux.Panes;
using WinMux.Shell.Chrome;
using WinMux.Shell.Localization;

namespace WinMux.Shell.Scripts;

/// <summary>恢复后等待用户主动运行的脚本窗格；恢复布局不会自动重新执行脚本。</summary>
internal sealed class ScriptPendingRuntime : IPaneRuntime
{
    private readonly RestoreDescriptor _descriptor;
    private readonly Control _view;

    /// <summary>构建等待用户确认运行的脚本窗格。</summary>
    public ScriptPendingRuntime(Pane pane, Func<Task> run)
    {
        ArgumentNullException.ThrowIfNull(pane);
        ArgumentNullException.ThrowIfNull(run);

        PaneId = pane.Id;
        Kind = pane.Kind;
        _descriptor = pane.Restore;

        var path = pane.Restore.Extras.GetValueOrDefault(ScriptKeys.Path) ?? string.Empty;
        var exists = path.Length > 0 && File.Exists(path);
        StatusMessage = exists
            ? Loc.T("script restored; not started", "脚本已恢复，但未启动")
            : Loc.T($"script not found: {path}", $"找不到脚本：{path}");

        var runButton = new Button
        {
            Content = Loc.T("Run script", "运行脚本"),
            IsEnabled = exists,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        runButton.Classes.Add(Theme.StatusButton);
        AutomationProperties.SetName(runButton, Loc.T("Run script", "运行脚本"));
        runButton.Click += (_, _) => _ = run();

        _view = new Border
        {
            Background = Palette.DialogBrush,
            BorderBrush = Palette.EdgeBrush,
            BorderThickness = new Thickness(1),
            Child = new ScrollViewer
            {
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                Content = new StackPanel
                {
                    Margin = new Thickness(14),
                    Spacing = 8,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = pane.Title,
                            TextWrapping = TextWrapping.Wrap,
                            FontWeight = FontWeight.SemiBold,
                            Foreground = Palette.TextBrush,
                        },
                        new TextBlock
                        {
                            Text = path,
                            TextWrapping = TextWrapping.Wrap,
                            Foreground = Palette.MutedTextBrush,
                        },
                        new TextBlock
                        {
                            Text = exists
                                ? Loc.T("Restored paused. WinMux does not re-run scripts on startup.",
                                    "已恢复并暂停。WinMux 不会在启动时重新运行脚本。")
                                : Loc.T("The script file is missing. Restore it or remove this tab.",
                                    "脚本文件已丢失。请恢复该文件或移除此标签。"),
                            TextWrapping = TextWrapping.Wrap,
                            Foreground = exists ? Palette.MutedTextBrush : Palette.DangerBrush,
                        },
                        runButton,
                    },
                },
            },
        };
    }

    public PaneId PaneId { get; }
    public PaneKind Kind { get; }
    public Control View => _view;
    public string? StatusMessage { get; }
    public event EventHandler? StateChanged { add { } remove { } }

    public bool Focus() => _view.Focus();
    public void Arrange(PaneArrangement arrangement) { }
    public void RefreshRestoreState() { }
    public RestoreDescriptor CaptureRestoreDescriptor() => _descriptor;

    public ValueTask<PaneCloseResult> CloseAsync(PaneCloseReason reason, CancellationToken token = default) =>
        ValueTask.FromResult(PaneCloseResult.Success());

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
