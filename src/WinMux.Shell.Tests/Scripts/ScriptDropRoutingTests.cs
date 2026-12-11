using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media;
using WinMux.Shell.Scripts;

namespace WinMux.Shell.Tests.Scripts;

/// <summary>
/// 外部拖放的路由前提.
///
/// Avalonia 12 的 DragDropDevice 只把事件交给"指针下那个控件", 并要求该控件自身的 AllowDrop
/// 为 true; 处理器挂在祖先(画布)上时, 事件必须能冒泡到祖先. 这两条前提一旦不成立, 拖放
/// 就会表现为"完全没有反应", 且与过滤逻辑无关, 所以单独固定住.
/// </summary>
public sealed class ScriptDropRoutingTests
{
    [Fact]
    public Task A_drop_over_a_child_control_reaches_handlers_on_the_canvas() => Headless.RunAsync(async () =>
    {
        await Task.Yield();
        var canvas = new Canvas { Background = Brushes.Black };
        var pane = new Border { Background = Brushes.Transparent };
        canvas.Children.Add(pane);
        var window = new Window { Width = 400, Height = 300, Content = canvas };
        window.Show();
        window.UpdateLayout();

        DragDrop.SetAllowDrop(canvas, true);

        var dragOverCount = 0;
        var dropCount = 0;
        canvas.AddHandler(DragDrop.DragOverEvent, (object? _, DragEventArgs e) =>
        {
            dragOverCount++;
            e.DragEffects = DragDropEffects.Copy;
            e.Handled = true;
        });
        canvas.AddHandler(DragDrop.DropEvent, (object? _, DragEventArgs e) =>
        {
            dropCount++;
            e.DragEffects = DragDropEffects.Copy;
            e.Handled = true;
        });

        Assert.True(DragDrop.GetAllowDrop(pane), "AllowDrop 必须继承到窗格控件, 否则命中目标为空.");

        var transfer = new DataTransfer();
        transfer.Add(DataTransferItem.Create(DataFormat.Text, "hello"));
        var point = new Point(200, 150);
        window.DragDrop(point, RawDragEventType.DragEnter, transfer, DragDropEffects.Copy, RawInputModifiers.None);
        window.DragDrop(point, RawDragEventType.DragOver, transfer, DragDropEffects.Copy, RawInputModifiers.None);
        window.DragDrop(point, RawDragEventType.Drop, transfer, DragDropEffects.Copy, RawInputModifiers.None);

        Assert.True(dragOverCount > 0, "DragOver 没有到达画布处理器.");
        Assert.True(dropCount > 0, "Drop 没有到达画布处理器.");
        window.Close();
    });

    [Fact]
    public Task A_file_item_survives_the_journey_through_TryGetFiles() => Headless.RunAsync(async () =>
    {
        var root = Directory.CreateTempSubdirectory("winmux-drop-file-").FullName;
        try
        {
            var script = Path.Combine(root, "hello world.ps1");
            await File.WriteAllTextAsync(script, "Write-Host 'hi'");

            var canvas = new Canvas { Background = Brushes.Black };
            var window = new Window { Width = 400, Height = 300, Content = canvas };
            window.Show();
            window.UpdateLayout();
            DragDrop.SetAllowDrop(canvas, true);

            IReadOnlyList<string>? dropped = null;
            canvas.AddHandler(DragDrop.DropEvent, (object? _, DragEventArgs e) =>
            {
                ScriptDropRouter.TryGetScriptPaths(e, out var paths);
                dropped = paths;
                e.Handled = true;
            });

            // 无头平台的存储提供者就是真实实现: 拿到的 IStorageItem 与 OLE 拖放给出的是同类对象.
            var item = await window.StorageProvider.TryGetFileFromPathAsync(new Uri(script));
            Assert.NotNull(item);

            var transfer = new DataTransfer();
            transfer.Add(DataTransferItem.CreateFile(item));
            window.DragDrop(new Point(200, 150), RawDragEventType.DragEnter, transfer, DragDropEffects.Copy, RawInputModifiers.None);
            window.DragDrop(new Point(200, 150), RawDragEventType.DragOver, transfer, DragDropEffects.Copy, RawInputModifiers.None);
            window.DragDrop(new Point(200, 150), RawDragEventType.Drop, transfer, DragDropEffects.Copy, RawInputModifiers.None);

            Assert.NotNull(dropped);
            Assert.Equal([script], dropped);
            window.Close();
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    });
}
