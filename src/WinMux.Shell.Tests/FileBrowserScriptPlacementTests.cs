using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using WinMux.Core.Layout;
using WinMux.Core.Model;
using WinMux.Core.Settings;
using WinMux.Shell.FileBrowser;
using WinMux.Shell.Localization;

namespace WinMux.Shell.Tests;

/// <summary>验证脚本标签与文件浏览器的左右分区。</summary>
public sealed class FileBrowserScriptPlacementTests
{
    /// <summary>没有左侧终端时在目录左侧创建窗格，后续脚本复用该终端组。</summary>
    [Fact]
    public void Scripts_stay_left_of_the_directory_in_their_own_stack()
    {
        var browser = NewPane(PaneKind.FileBrowser);
        var first = NewPane(PaneKind.Terminal);
        var second = NewPane(PaneKind.Terminal);
        var layout = new LayoutTree(browser);
        Assert.Null(MainWindow.FindTerminalLeftOfBrowser(layout.Find(browser.Id)!));

        layout.Split(browser.Id, SplitDirection.Columns, first, before: true);
        var target = MainWindow.FindTerminalLeftOfBrowser(layout.Find(browser.Id)!);
        Assert.Equal(first.Id, target);
        layout.AddTab(target!.Value, second);

        var columns = Assert.IsType<SplitNode>(layout.Root);
        Assert.Equal(new[] { first.Id, second.Id }, columns.Children[0].Leaves().Select(leaf => leaf.Pane.Id));
        Assert.Equal(browser.Id, Assert.IsType<LeafNode>(columns.Children[1]).Pane.Id);
        Assert.Equal(second.Id, layout.Focused);
    }

    /// <summary>避免把脚本加入已有文件浏览器标签的混合分组。</summary>
    [Fact]
    public void Existing_mixed_stack_is_not_used_for_scripts()
    {
        var browser = NewPane(PaneKind.FileBrowser);
        var mixedBrowser = NewPane(PaneKind.FileBrowser);
        var terminal = NewPane(PaneKind.Terminal);
        var layout = new LayoutTree(browser);
        layout.Split(browser.Id, SplitDirection.Columns, mixedBrowser, before: true);
        layout.AddTab(mixedBrowser.Id, terminal);

        Assert.Null(MainWindow.FindTerminalLeftOfBrowser(layout.Find(browser.Id)!));
    }

    /// <summary>验证目录列表的键盘入口会发出运行请求，并提供中文右键入口。</summary>
    [Fact]
    public Task Directory_row_requests_script_execution() => Headless.RunAsync(async () =>
    {
        var directory = Directory.CreateTempSubdirectory("winmux-script-row-");
        var previousLanguage = Loc.Current;
        try
        {
            Loc.Apply(UiLanguage.SimplifiedChinese);
            var path = Path.Combine(directory.FullName, "示例脚本.ps1");
            await File.WriteAllTextAsync(path, "# 测试仅检查事件转发。");
            await using var runtime = new FileBrowserPaneRuntime(NewPane(PaneKind.FileBrowser), directory.FullName);
            string? requested = null;
            runtime.ScriptRunRequested += file => requested = file;
            await runtime.InitializeAsync(CancellationToken.None);

            var window = new Window { Width = 540, Height = 380, Content = runtime.View };
            try
            {
                window.Show();
                window.UpdateLayout();
                var list = Assert.Single(runtime.View.GetVisualDescendants().OfType<ListBox>());
                Assert.Contains(list.ContextMenu!.Items.OfType<MenuItem>(), item => Equals(item.Header, "运行脚本"));
                list.SelectedIndex = 0;
                list.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                Assert.Equal(path, requested);
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            Loc.Apply(previousLanguage);
            directory.Delete(recursive: true);
        }
    });

    /// <summary>构造布局测试使用的窗格描述。</summary>
    private static Pane NewPane(PaneKind kind) =>
        new(PaneId.New(), kind, kind.Value, new RestoreDescriptor { Kind = kind });
}
