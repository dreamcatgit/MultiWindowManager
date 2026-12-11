using WinMux.Core.Model;
using WinMux.Core.Scripts;
using WinMux.Shell.Scripts;

namespace WinMux.Shell.Tests.Scripts;

public sealed class ScriptPaneFactoryTests
{
    [Fact]
    public void Create_BuildsTerminalPaneWithScriptIdentity()
    {
        var path = Path.Combine(Path.GetTempPath(), "demo script.ps1");

        var pane = ScriptPaneFactory.Create(path, "demo");

        Assert.Equal(PaneKind.Terminal, pane.Kind);
        Assert.Equal("demo script", pane.Title);
        Assert.True(pane.Restore.TitleIsCustom);
        Assert.False(string.IsNullOrWhiteSpace(pane.Restore.Program));

        var fullPath = Path.GetFullPath(path);
        Assert.Equal(fullPath, pane.Restore.Extras[ScriptKeys.Path]);
        Assert.Equal("demo", pane.Restore.Extras[ScriptKeys.Id]);

        var arguments = pane.Restore.Args;
        Assert.Equal("-File", arguments[arguments.Count - 2]);
        Assert.Equal(fullPath, arguments[arguments.Count - 1]);
    }

    [Fact]
    public void Create_DerivesAnIdWhenNoneIsGiven()
    {
        var path = Path.Combine(Path.GetTempPath(), "Nightly Build.ps1");

        var pane = ScriptPaneFactory.Create(path);

        Assert.Equal("nightly-build", pane.Restore.Extras[ScriptKeys.Id]);
    }
}
