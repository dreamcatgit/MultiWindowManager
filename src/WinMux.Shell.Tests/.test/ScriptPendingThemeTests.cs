using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WinMux.Core.Settings;
using WinMux.Shell.Chrome;
using WinMux.Shell.Scripts;

namespace WinMux.Shell.Tests;

/// <summary>验证脚本状态面板在深浅主题、窄窗口和按钮交互状态下的实际配色。</summary>
public sealed class ScriptPendingThemeTests
{
    /// <summary>对实际呈现的文字与按钮前景进行对比度检查，缺失文件保持禁用状态。</summary>
    [Theory]
    [InlineData(false, 320, 240, true)]
    [InlineData(false, 800, 600, true)]
    [InlineData(true, 320, 240, true)]
    [InlineData(true, 800, 600, true)]
    [InlineData(false, 320, 240, false)]
    [InlineData(true, 320, 240, false)]
    public Task Status_text_and_button_remain_readable(bool dark, int width, int height, bool exists) => Headless.RunSync(() =>
    {
        var previousPreference = Palette.Preference;
        var application = Application.Current!;
        var previousVariant = application.RequestedThemeVariant;
        var platformColors = application.PlatformSettings!.GetColorValues();
        var directory = Path.Combine(Environment.CurrentDirectory, ".test", "script-status", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "用于验证长路径换行的脚本文件名称.ps1");
        if (exists) File.WriteAllText(path, "# 仅验证存在性，不执行此测试脚本。\n");
        Window? window = null;
        try
        {
            Palette.Preference = dark ? ThemePreference.Dark : ThemePreference.Light;
            Palette.Apply(new PlatformColorValues { ThemeVariant = dark ? PlatformThemeVariant.Dark : PlatformThemeVariant.Light, AccentColor1 = Colors.Blue });
            // 故意使用相反的 Fluent 主题，确保状态按钮不从相反主题继承文字颜色。
            application.RequestedThemeVariant = dark ? ThemeVariant.Light : ThemeVariant.Dark;
            var pane = ScriptPaneFactory.Create(path);
            pane.Title = string.Concat(Enumerable.Repeat("较长的脚本状态标题", 6));
            var calls = 0;
            var runtime = new ScriptPendingRuntime(pane, () => { calls++; return Task.CompletedTask; });
            var border = Assert.IsType<Border>(runtime.View);
            window = new Window { Width = width, Height = height, Content = runtime.View };
            window.Styles.Add(Theme.Build());
            window.Show();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.Same(Palette.DialogBrush, border.Background);
            var button = Assert.Single(border.GetVisualDescendants().OfType<Button>(), control => control.Classes.Contains(Theme.StatusButton));
            Assert.Contains(Theme.StatusButton, button.Classes);
            Assert.Equal(exists, button.IsEnabled);
            Assert.Equal(0, calls);
            var content = Assert.IsType<StackPanel>(Assert.IsType<ScrollViewer>(border.Child).Content);
            var labels = content.GetVisualDescendants().OfType<TextBlock>().Where(label => !label.GetVisualAncestors().Contains(button)).ToArray();
            Assert.Equal(3, labels.Length);
            foreach (var label in labels)
            {
                Assert.True(Contrast(ColorOf(label.Foreground), ColorOf(border.Background)) >= 4.5);
                Assert.True(label.Bounds.Width <= width - 20);
                Assert.Equal(TextWrapping.Wrap, label.TextWrapping);
            }
            button.BringIntoView();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            var location = button.TranslatePoint(default, window)!.Value;
            Assert.True(location.Y >= 0 && location.Y + button.Bounds.Height <= height + 1);
            var presenter = button.GetVisualDescendants().OfType<ContentPresenter>().First();
            var states = exists ? new[] { "", ":pointerover", ":pressed" } : new[] { ":disabled" };
            foreach (var state in states)
            {
                var classes = (IPseudoClasses)button.Classes;
                classes.Set(":pointerover", state == ":pointerover" || state == ":pressed");
                classes.Set(":pressed", state == ":pressed");
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var background = Blend(ColorOf(presenter.Background), ColorOf(border.Background));
                Assert.True(Contrast(ColorOf(presenter.Foreground), background) >= 4.5, $"按钮状态 {state} 的对比度不足");
                var text = presenter.GetVisualDescendants().OfType<TextBlock>().First();
                Assert.True(Contrast(ColorOf(text.Foreground), background) >= 4.5);
            }
        }
        finally
        {
            window?.Close();
            Palette.Preference = previousPreference;
            Palette.Apply(platformColors);
            application.RequestedThemeVariant = previousVariant;
        }
    });

    /// <summary>读取呈现层实际使用的实色画刷。</summary>
    private static Color ColorOf(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;

    /// <summary>计算半透明颜色在实际面板背景上的混合结果。</summary>
    private static Color Blend(Color foreground, Color background)
    {
        var alpha = foreground.A / 255.0;
        return Color.FromRgb((byte)Math.Round(foreground.R * alpha + background.R * (1 - alpha)),
            (byte)Math.Round(foreground.G * alpha + background.G * (1 - alpha)),
            (byte)Math.Round(foreground.B * alpha + background.B * (1 - alpha)));
    }

    /// <summary>计算文字与背景的相对亮度对比度。</summary>
    private static double Contrast(Color foreground, Color background)
    {
        var text = Luminance(Blend(foreground, background));
        var fill = Luminance(background);
        return (Math.Max(text, fill) + 0.05) / (Math.Min(text, fill) + 0.05);
    }

    /// <summary>将 sRGB 转换为用于对比度计算的线性亮度。</summary>
    private static double Luminance(Color color)
    {
        // 每个通道先去除 sRGB 伽马，再按相对亮度系数加权。
        static double Linear(byte channel)
        {
            var value = channel / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
    }
}
