using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WinMux.Core.Layout;
using WinMux.Core.Model;
using WinMux.Shell.Chrome;

namespace WinMux.Shell.Tests;

/// <summary>
/// The run-state badge and the attention dot are independent: one must never hide the other.
///
/// This is the test-plan row "badge 与 waiting 互不覆盖". The badge is a short label
/// ("running" / "exit N"); the waiting indicator is the small accent dot. A tab carrying a split
/// resolves both independently from its leaves, so both can legitimately show at once.
/// </summary>
public sealed class BadgeTabTests
{
    private static TabStripCommands NoCommands() => new(
        _ => { }, _ => { }, _ => Task.CompletedTask, _ => { }, (_, _, _) => { }, _ => { }, (_, _) => { }, _ => { });

    private sealed record Panes(Pane Plain, Pane Visible, Pane Buried)
    {
        public static Panes Create() =>
            new(Pane.Terminal("plain"), Pane.Terminal("visible"), Pane.Terminal("buried"));
    }

    private static Control Build(Panes panes, Func<PaneId, string?>? waiting, Func<PaneId, string?>? badge)
    {
        var split = new SplitNode(
            SplitDirection.Columns, [new LeafNode(panes.Visible), new LeafNode(panes.Buried)]);
        var stack = new StackNode([new LeafNode(panes.Plain), split], activeIndex: 0);

        var strip = TabStripView.Build(
            new WinMux.Core.Layout.TabStrip(stack, new WinMux.Core.Layout.Rect(0, 0, 480, 32), TabStripPlacement.Top),
            panes.Plain.Id,
            NoCommands(),
            waiting,
            badge);

        var window = new Window { Width = 480, Height = 64, Content = strip };
        window.Show();
        window.Measure(new Avalonia.Size(480, 64));
        window.Arrange(new Avalonia.Rect(0, 0, 480, 64));
        Dispatcher.UIThread.RunJobs();
        return strip;
    }

    /// <summary>The accent dot: a 7px round border, which nothing else in a tab is.</summary>
    private static int DotCount(Control strip) => strip.GetVisualDescendants().OfType<Border>()
        .Count(b => b.Width is > 0 and <= 10 && b.Height is > 0 and <= 10);

    /// <summary>Badge labels are found by their exact short text; titles are deliberately different.</summary>
    private static int BadgeCount(Control strip, string text) => strip.GetVisualDescendants()
        .OfType<TextBlock>().Count(t => t.Text == text);

    [Fact]
    public Task No_badge_and_no_dot_when_neither_is_set() => Headless.RunSync(() =>
    {
        var strip = Build(Panes.Create(), waiting: null, badge: null);
        Assert.Equal(0, DotCount(strip));
        Assert.Equal(0, BadgeCount(strip, "running"));
    });

    [Fact]
    public Task Badge_and_waiting_dot_coexist_on_the_same_tab() => Headless.RunSync(() =>
    {
        var panes = Panes.Create();

        // Same pane asks for attention AND reports a run state — both must render; the dot must
        // not suppress the badge, nor the badge the dot.
        var strip = Build(panes,
            waiting: id => id == panes.Plain.Id ? "needs input" : null,
            badge: id => id == panes.Plain.Id ? "running" : null);

        Assert.Equal(1, DotCount(strip));
        Assert.Equal(1, BadgeCount(strip, "running"));
    });

    [Fact]
    public Task Badge_on_one_tab_and_dot_on_another_do_not_interfere() => Headless.RunSync(() =>
    {
        var panes = Panes.Create();

        var strip = Build(panes,
            waiting: id => id == panes.Plain.Id ? "ring" : null,
            badge: id => id == panes.Buried.Id ? "exit 0" : null);

        // Plain tab: dot only. The split tab (holding buried): badge only.
        Assert.Equal(1, DotCount(strip));
        Assert.Equal(1, BadgeCount(strip, "exit 0"));
        Assert.Equal(0, BadgeCount(strip, "running"));
    });
}
