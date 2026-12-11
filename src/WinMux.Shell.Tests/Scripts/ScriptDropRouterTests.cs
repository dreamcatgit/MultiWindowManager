using WinMux.Shell.Scripts;

namespace WinMux.Shell.Tests.Scripts;

public sealed class ScriptDropRouterTests
{
    [Fact]
    public void FilterPaths_KeepsExistingPs1AndPs1mAndPreservesOrder()
    {
        using var temp = new TempScriptDirectory();
        var first = temp.Write("a.ps1");
        var second = temp.Write("b.PS1");
        var module = temp.Write("c.psm1");
        var text = temp.Write("d.txt");
        var directory = temp.CreateDirectory("folder.ps1");
        var missing = Path.Combine(temp.Path, "missing.ps1");

        var result = ScriptDropRouter.FilterPaths(
        [
            first,
            first,
            module,
            text,
            directory,
            null,
            " ",
            missing,
            second,
        ]);

        // .psm1 is runnable (imported as a module), so it is kept in drop order alongside .ps1;
        // duplicates, non-scripts, directories and missing files are dropped.
        Assert.Equal([first, module, second], result);
    }

    [Fact]
    public void FilterPaths_DeduplicatesIgnoringCase()
    {
        using var temp = new TempScriptDirectory();
        var lower = temp.Write("build.ps1");
        var upper = Path.Combine(temp.Path, "BUILD.PS1");

        var result = ScriptDropRouter.FilterPaths([lower, upper]);

        Assert.Single(result);
    }

    private sealed class TempScriptDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "winmux-script-tests-" + Guid.NewGuid().ToString("N"));

        public TempScriptDirectory() => Directory.CreateDirectory(Path);

        public string Write(string name)
        {
            var path = System.IO.Path.Combine(Path, name);
            File.WriteAllText(path, "exit 0");
            return path;
        }

        public string CreateDirectory(string name)
        {
            var path = System.IO.Path.Combine(Path, name);
            Directory.CreateDirectory(path);
            return path;
        }

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
