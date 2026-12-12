using WinMux.Core.Scripts;

namespace WinMux.Tests.Scripts;

public sealed class ScriptsFileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "winmux-scripts-file-" + Guid.NewGuid().ToString("N"));

    public ScriptsFileTests() => Directory.CreateDirectory(_dir);

    private string PathFor(string name) => Path.Combine(_dir, name);

    private static ScriptEntry Entry(string id, string path, string name = "") => new()
    {
        Id = ScriptId.Create(id),
        Name = name.Length == 0 ? id : name,
        Path = path,
        Arguments = ["-Verbose"],
        ExecutionPolicy = ScriptExecutionPolicy.Bypass,
        LoadProfile = true,
        KeepOpen = true,
        RunCount = 3,
        LastRunAt = new DateTimeOffset(2026, 12, 9, 22, 0, 0, TimeSpan.Zero),
    };

    /// <summary>模拟直接启动 WinMux 时数据目录尚未创建。</summary>
    [Fact]
    public async Task MissingFile_LoadsAsEmptyWithNoErrors()
    {
        var directory = PathFor("first-launch");
        var path = Path.Combine(directory, ScriptsFile.FileName);
        Assert.False(Directory.Exists(directory));

        var result = await ScriptsFile.LoadAsync(path);

        Assert.True(result.Loaded);
        Assert.Empty(result.Errors);
        Assert.Empty(result.Catalog.All);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task SaveThenLoad_RoundTripsEveryField()
    {
        var path = PathFor("roundtrip.toml");
        var entry = Entry("nightly-build", @"C:\work\with space\build.ps1");

        await ScriptsFile.SaveAsync(path, ScriptCatalog.From([entry]));
        var result = await ScriptsFile.LoadAsync(path);

        Assert.True(result.Loaded, "errors: " + string.Join("; ", result.Errors));
        Assert.Empty(result.Errors);
        var loaded = Assert.Single(result.Catalog.All);
        Assert.Equal(entry.Id, loaded.Id);
        Assert.Equal(entry.Path, loaded.Path);
        Assert.Equal(entry.Arguments, loaded.Arguments);
        Assert.Equal(entry.ExecutionPolicy, loaded.ExecutionPolicy);
        Assert.Equal(entry.LoadProfile, loaded.LoadProfile);
        Assert.Equal(entry.KeepOpen, loaded.KeepOpen);
        Assert.Equal(entry.RunCount, loaded.RunCount);
        Assert.Equal(entry.LastRunAt, loaded.LastRunAt);
    }

    [Fact]
    public async Task InvalidToml_ReturnsErrorsAndDoesNotThrow()
    {
        var path = PathFor("broken.toml");
        await File.WriteAllTextAsync(path, "this is = = not toml [[[");

        var result = await ScriptsFile.LoadAsync(path);

        Assert.False(result.Loaded);
        Assert.NotEmpty(result.Errors);
        Assert.Empty(result.Catalog.All);
        // The bad file must still be on disk for the user to fix.
        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task OneBadEntry_DoesNotSinkTheRest()
    {
        var path = PathFor("mixed.toml");
        await File.WriteAllTextAsync(path, """
            version = 1

            [[scripts]]
            id = 'good'
            name = 'good'
            path = 'C:\work\good.ps1'

            [[scripts]]
            id = 'bad id'
            name = 'bad'
            path = 'C:\work\bad.ps1'

            [[scripts]]
            id = 'also-good'
            name = 'also good'
            path = 'C:\work\also.ps1'
            """);

        var result = await ScriptsFile.LoadAsync(path);

        Assert.Equal(["good", "also-good"], result.Catalog.All.Select(e => e.Id.Value));
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public async Task MutateAsync_AppliesAndPersistsUnderTheLock()
    {
        var path = PathFor("mutate.toml");
        await ScriptsFile.SaveAsync(path, ScriptCatalog.From([Entry("a", @"C:\a.ps1")]));

        var result = await ScriptsFile.MutateAsync(path, catalog =>
            catalog.Without(ScriptId.Create("a")).With(Entry("b", @"C:\b.ps1")));

        Assert.Equal(["b"], result.Catalog.All.Select(e => e.Id.Value));
        var reloaded = await ScriptsFile.LoadAsync(path);
        Assert.Equal(["b"], reloaded.Catalog.All.Select(e => e.Id.Value));
    }

    [Fact]
    public async Task MutateAsync_LostUpdateIsImpossibleForConcurrentWriters()
    {
        var path = PathFor("concurrent.toml");
        await ScriptsFile.SaveAsync(path, ScriptCatalog.Empty);

        var writers = Enumerable.Range(0, 8)
            .Select(n => ScriptsFile.MutateAsync(path, catalog =>
                catalog.With(Entry($"script-{n}", $@"C:\s{n}.ps1"))))
            .ToArray();
        await Task.WhenAll(writers);

        var result = await ScriptsFile.LoadAsync(path);
        Assert.Equal(8, result.Catalog.All.Count);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
