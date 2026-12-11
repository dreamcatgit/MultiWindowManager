using WinMux.Core.Scripts;

namespace WinMux.Tests.Scripts;

public sealed class ScriptCatalogTests
{
    private static ScriptEntry Entry(string id, string name = "", string path = "build.ps1") => new()
    {
        Id = ScriptId.Create(id),
        Name = name.Length == 0 ? id : name,
        Path = path,
    };

    [Fact]
    public void With_AddsNewAndReplacesExistingWithoutReordering()
    {
        var catalog = ScriptCatalog.From([Entry("a"), Entry("b"), Entry("c")]);

        catalog = catalog.With(Entry("b", name: "renamed"));

        Assert.Equal(["a", "b", "c"], catalog.All.Select(e => e.Id.Value));
        Assert.Equal("renamed", catalog.Find(ScriptId.Create("b"))!.Name);
    }

    [Fact]
    public void Without_RemovesByIdAndLeavesUnknownIdsAlone()
    {
        var catalog = ScriptCatalog.From([Entry("a"), Entry("b")]);

        Assert.Equal(["a"], catalog.Without(ScriptId.Create("b")).All.Select(e => e.Id.Value));
        Assert.Equal(["a", "b"], catalog.Without(ScriptId.Create("missing")).All.Select(e => e.Id.Value));
    }

    [Fact]
    public void DuplicateIdsInFromKeepTheLastCopy()
    {
        var catalog = ScriptCatalog.From([Entry("a", "first"), Entry("a", "second")]);

        Assert.Single(catalog.All);
        Assert.Equal("second", catalog.All[0].Name);
    }

    [Fact]
    public void MakeUniqueId_SuffixesRepeatedNames()
    {
        var catalog = ScriptCatalog.From([Entry("build"), Entry("build-2")]);

        Assert.Equal("build-3", catalog.MakeUniqueId("build").Value);
    }

    [Fact]
    public void MakeUniqueId_AcceptsANameThatIsAlreadyFree()
    {
        Assert.Equal("nightly", ScriptCatalog.Empty.MakeUniqueId("Nightly").Value);
    }

    [Fact]
    public void Search_MatchesNamePathAndGroup()
    {
        var catalog = ScriptCatalog.From([
            Entry("a") with { Name = "deploy", Path = @"C:\ops\deploy.ps1", Group = "ops" },
            Entry("b") with { Name = "build", Path = @"C:\dev\build.ps1", Group = "dev" },
        ]);

        Assert.Single(catalog.Search("deploy"));
        Assert.Single(catalog.Search(@"C:\dev"));
        Assert.Single(catalog.Search("ops"));
        Assert.Equal(2, catalog.Search("").Count());
    }

    [Fact]
    public void Grouped_PutsTheEmptyGroupFirst()
    {
        var catalog = ScriptCatalog.From([
            Entry("a") with { Group = "build" },
            Entry("b") with { Group = "" },
            Entry("c") with { Group = "build" },
        ]);

        var groups = catalog.Grouped().ToArray();
        Assert.Equal("", groups[0].Key);
        Assert.Equal(2, groups[1].Count());
    }
}
