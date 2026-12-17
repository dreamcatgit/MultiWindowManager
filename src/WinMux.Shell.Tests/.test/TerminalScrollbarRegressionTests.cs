using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;

namespace WinMux.Shell.Tests;

/// <summary>验证终端滚动条的实际鼠标交互。</summary>
public sealed partial class TerminalControlIntegrationTests
{
    /// <summary>在不同窗口尺寸与退出状态下，长按滑块可到达历史两端，松开后不再滚动。</summary>
    [Theory]
    [InlineData(480, 240, false)]
    [InlineData(800, 480, false)]
    [InlineData(480, 240, true)]
    [InlineData(320, 200, false)]
    public Task Scrollbar_drag_preserves_selection_and_releases_capture(int width, int height, bool exited) => Headless.RunAsync(async () =>
    {
        using var terminal = new Fixture();
        terminal.Window.Width = width;
        terminal.Window.Height = height;
        terminal.Window.Content = null;
        var canvas = new Canvas();
        terminal.Control.Width = width - 40;
        terminal.Control.Height = height - 40;
        Canvas.SetLeft(terminal.Control, 20);
        Canvas.SetTop(terminal.Control, 20);
        canvas.Children.Add(terminal.Control);
        terminal.Window.Content = canvas;
        terminal.Window.UpdateLayout();
        terminal.Output(string.Concat(Enumerable.Range(0, 200).Select(i => $"line {i}\r\n")));
        Dispatcher.UIThread.RunJobs();
        if (exited)
        {
            var observe = typeof(TerminalPaneControl).GetMethod("ObserveExitAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var pending = (Task)observe.Invoke(terminal.Control, [terminal.Pty])!;
            terminal.Pty.CompleteExit(0);
            await pending;
            Dispatcher.UIThread.RunJobs();
        }
        terminal.Viewport.SetSelection(new TerminalPosition(0, 0), new TerminalPosition(1, 3));
        var selection = terminal.Viewport.Selection;
        var thumb = terminal.Control.ScrollbarThumb();
        Assert.True(thumb.Height > 0);
        Assert.InRange(thumb.Width, 1, 8);
        var start = terminal.Control.TranslatePoint(new Avalonia.Point(thumb.X + thumb.Width / 2, thumb.Y + thumb.Height / 2), terminal.Window)!.Value;
        terminal.Window.MouseDown(start, MouseButton.Left);
        terminal.Window.MouseMove(new Avalonia.Point(start.X, -20), RawInputModifiers.LeftMouseButton);
        Assert.Equal(terminal.Engine.ScrollbackCount, terminal.Viewport.ScrollOffset);
        Assert.Equal(selection, terminal.Viewport.Selection);
        terminal.Window.MouseMove(new Avalonia.Point(start.X, height + 20), RawInputModifiers.LeftMouseButton);
        Assert.Equal(0, terminal.Viewport.ScrollOffset);
        terminal.Window.MouseUp(new Avalonia.Point(start.X, height + 20), MouseButton.Left);
        terminal.Window.MouseMove(new Avalonia.Point(start.X, 0));
        Assert.Equal(0, terminal.Viewport.ScrollOffset);
        Assert.Equal(selection, terminal.Viewport.Selection);
    });

    /// <summary>轨道点击使用标准控件翻页，返回底部和进入无历史屏幕后同步滑块状态。</summary>
    [Fact]
    public Task Native_scrollbar_pages_and_tracks_buffer_changes() => Headless.RunSync(() =>
    {
        using var terminal = new Fixture();
        var scrollbar = Assert.Single(terminal.Control.GetVisualDescendants().OfType<ScrollBar>());
        Assert.False(scrollbar.IsVisible);
        terminal.Output(string.Concat(Enumerable.Range(0, 150).Select(i => $"row {i}\r\n")));
        var thumb = terminal.Control.ScrollbarThumb();
        Assert.True(scrollbar.IsVisible);
        terminal.Window.MouseDown(new Avalonia.Point(thumb.X + thumb.Width / 2, 15), MouseButton.Left);
        terminal.Window.MouseUp(new Avalonia.Point(thumb.X + thumb.Width / 2, 15), MouseButton.Left);
        Assert.True(terminal.Viewport.ScrollOffset > 0);
        terminal.Viewport.ScrollToBottom();
        Assert.Equal(scrollbar.Maximum, scrollbar.Value);
        terminal.Output("\u001b[?1049h");
        typeof(TerminalPaneControl).GetMethod("RefreshOutputView", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(terminal.Control, null);
        Assert.False(scrollbar.IsVisible);
        Assert.Equal(0, terminal.Viewport.ScrollOffset);
    });

    /// <summary>关闭正文、任务说明和退出提示跟随同一中英文设置。</summary>
    [Theory]
    [InlineData(WinMux.Core.Settings.UiLanguage.SimplifiedChinese)]
    [InlineData(WinMux.Core.Settings.UiLanguage.English)]
    public Task Close_and_exit_messages_use_the_selected_language(WinMux.Core.Settings.UiLanguage language) => Headless.RunSync(() =>
    {
        var previous = Localization.Loc.Current;
        try
        {
            Localization.Loc.Apply(language);
            var assessment = WinMux.Shell.Panes.TerminalCloseProtection.Assess(10,
                [new(10, 1, "cmd.exe"), new(11, 10, "python.exe")]);
            var message = WinMux.Shell.Panes.TerminalCloseProtection.ConfirmationMessage(assessment.Description);
            if (language == WinMux.Core.Settings.UiLanguage.SimplifiedChinese)
            {
                Assert.Contains("任务可能会中断", message);
                Assert.Contains("正在运行的程序：python.exe", message);
                Assert.DoesNotContain("running programs", message);
                Assert.Contains("退出码：7", TerminalPaneControl.ExitBannerText(7, null));
                Assert.Contains("按 Enter 重试", TerminalPaneControl.ExitBannerText(7, "失败详情"));
            }
            else
            {
                Assert.Contains("Closing will end", message);
                Assert.Contains("running programs: python.exe", message);
                Assert.Contains("code 7", TerminalPaneControl.ExitBannerText(7, null));
                Assert.Contains("Enter to retry", TerminalPaneControl.ExitBannerText(7, "error"));
            }
        }
        finally
        {
            Localization.Loc.Apply(previous);
        }
    });
}
