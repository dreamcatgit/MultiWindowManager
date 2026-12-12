using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.VisualTree;
using WinMux.Core.Settings;
using WinMux.Shell.Chrome;
using WinMux.Shell.Cwd;

namespace WinMux.Shell.Tests;

/// <summary>检查工作目录设置在两种主题和窗口尺寸下的显示。</summary>
public sealed class CwdIntegrationThemeTests
{
    /// <summary>确认已呈现的文字使用对应主题，底部操作在窄窗口中仍然可见。</summary>
    [Theory]
    [InlineData(PlatformThemeVariant.Light, 520, 360)]
    [InlineData(PlatformThemeVariant.Light, 680, 520)]
    [InlineData(PlatformThemeVariant.Dark, 520, 360)]
    [InlineData(PlatformThemeVariant.Dark, 680, 520)]
    public Task Dialog_uses_theme_palette_and_keeps_footer_visible(PlatformThemeVariant variant, int width, int height) =>
        Headless.RunSync(() =>
        {
            var previousPreference = Palette.Preference;
            var application = Application.Current!;
            var previousVariant = application.RequestedThemeVariant;
            var platformColors = application.PlatformSettings!.GetColorValues();
            Palette.Preference = ThemePreference.System;
            try
            {
                Palette.Apply(new PlatformColorValues { ThemeVariant = variant, AccentColor1 = Colors.Blue });
                application.RequestedThemeVariant = variant == PlatformThemeVariant.Dark ? ThemeVariant.Dark : ThemeVariant.Light;
                var report = new ProfileInstallationReport(
                    [new ShellProfileStatus(CwdProfileShell.PowerShell, ProfileInstallState.Installed, "PROFILE-READY")]);
                var root = AppContext.BaseDirectory;
                var installer = new ProfileInstaller(
                    new ProfileInstallerPaths(Path.Combine(root, "windows.ps1"), Path.Combine(root, "pwsh.ps1"), root),
                    new CurrentUserCommandProcessorRegistry());
                var dialog = new CwdIntegrationWindow(installer, report) { Width = width, Height = height };
                try
                {
                    dialog.Show();
                    dialog.UpdateLayout();
                    var status = Assert.Single(dialog.GetVisualDescendants().OfType<TextBlock>(),
                        block => block.Text?.Contains("PROFILE-READY", StringComparison.Ordinal) is true);
                    Assert.Same(Palette.DialogBrush, dialog.Background);
                    Assert.Same(Palette.TextBrush, status.Foreground);
                    Assert.Equal(variant == PlatformThemeVariant.Dark, Palette.TextBrush.Color.R > Palette.DialogBrush.Color.R);

                    var footer = Assert.IsType<Border>(Assert.IsType<DockPanel>(dialog.Content).Children[0]);
                    var close = Assert.IsType<Button>(footer.Child);
                    var position = close.TranslatePoint(default, dialog);
                    Assert.NotNull(position);
                    Assert.True(close.Bounds.Height > 0);
                    Assert.InRange(position.Value.Y + close.Bounds.Height, height - 60, height);
                }
                finally
                {
                    dialog.Close();
                }
            }
            finally
            {
                Palette.Preference = previousPreference;
                Palette.Apply(platformColors);
                application.RequestedThemeVariant = previousVariant;
            }
        });
}
