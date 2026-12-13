using Avalonia.Controls;
using Avalonia.Threading;

namespace WinMux.Shell.Tests;

/// <summary>通过真实的 Windows 伪终端验证并发输出和隐藏标签恢复。</summary>
public sealed class ConcurrentTerminalOutputTests
{
    /// <summary>多路输出分别保留自己的末尾内容，隐藏窗格重新显示后也可查询。</summary>
    [Fact]
    public Task Concurrent_processes_keep_independent_output() => Headless.RunAsync(async () =>
    {
        if (!OperatingSystem.IsWindows()) return;

        const int paneCount = 4;
        var window = new Window { Width = 900, Height = 600 };
        var panels = new Grid();
        var panes = new List<TerminalPaneControl>();
        window.Content = panels;
        try
        {
            for (var i = 0; i < paneCount; i++)
            {
                var command = $"(for /L %j in (1,1,1500) do @echo 输出-{i}-%j) & echo WINMUX_DONE_{i}";
                var pane = new TerminalPaneControl(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                    ["/d", "/q", "/c", command], Environment.CurrentDirectory)
                {
                    IsVisible = i == 0,
                };
                panes.Add(pane);
                panels.Children.Add(pane);
            }
            window.Show();
            window.UpdateLayout();

            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            await Task.WhenAll(panes.Select(pane => pane.StartAsync(deadline.Token))).WaitAsync(deadline.Token);
            await Dispatcher.UIThread.InvokeAsync(() => panes[0].Focus(), DispatcherPriority.Input);

            while (panes.Any(pane => pane.LastExitCode is null))
                await Task.Delay(25, deadline.Token);

            for (var i = 0; i < paneCount; i++)
            {
                var pane = panes[i];
                Assert.Equal(0, pane.LastExitCode);
                panes[0].IsVisible = false;
                pane.IsVisible = true;
                while (!pane.Search($"WINMUX_DONE_{i}"))
                    await Task.Delay(25, deadline.Token);
                Assert.False(pane.Search($"WINMUX_DONE_{(i + 1) % paneCount}"));
                pane.IsVisible = false;
            }
        }
        finally
        {
            window.Close();
            foreach (var pane in panes) pane.Dispose();
        }
    });
}
