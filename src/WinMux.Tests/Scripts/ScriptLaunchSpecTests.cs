using WinMux.Core.Scripts;

namespace WinMux.Tests.Scripts;

public sealed class ScriptLaunchSpecTests
{
    private static ScriptEntry Entry(
        string path,
        string workingDirectory = "",
        ScriptExecutionPolicy policy = ScriptExecutionPolicy.RemoteSigned,
        bool loadProfile = false,
        bool keepOpen = false) => new()
    {
        Id = ScriptId.Create("nightly-build"),
        Name = "Nightly Build",
        Path = path,
        WorkingDirectory = workingDirectory,
        ExecutionPolicy = policy,
        LoadProfile = loadProfile,
        KeepOpen = keepOpen,
    };

    [Theory]
    [InlineData("build.ps1", true)]
    [InlineData("build.PS1", true)]
    [InlineData("module.psm1", true)]
    [InlineData("module.PSM1", true)]
    [InlineData("build.bat", false)]
    [InlineData("build.ps1.txt", false)]
    public void IsRunnable_AcceptsPs1AndPs1m(string path, bool expected) =>
        Assert.Equal(expected, ScriptLaunchSpec.IsRunnable(path));

    [Theory]
    [InlineData("build.ps1", false)]
    [InlineData("module.psm1", true)]
    [InlineData("module.PSM1", true)]
    [InlineData("build.bat", false)]
    public void IsModule_TrueOnlyForPs1m(string path, bool expected) =>
        Assert.Equal(expected, ScriptLaunchSpec.IsModule(path));

    [Fact]
    public void Build_ModuleIsImportedNotDotSourced()
    {
        // A .psm1 cannot be -File; it is imported so its functions live in the -NoExit session.
        // Runtime arguments are intentionally dropped — module import does not forward them.
        var plan = ScriptLaunchSpec.Build(
            Entry(@"C:\lib\tools.psm1", keepOpen: true),
            ["-Configuration", "Release"],
            "pwsh.exe");

        Assert.DoesNotContain("-File", plan.Arguments);
        Assert.Contains("-Command", plan.Arguments);
        Assert.Contains("Import-Module 'C:\\lib\\tools.psm1'", plan.Arguments);
        Assert.DoesNotContain("-Configuration", plan.Arguments);
        Assert.Contains("-NoExit", plan.Arguments);
    }

    [Fact]
    public void Build_PutsPolicyBeforeFileAndScriptArgumentsAfter()
    {
        var plan = ScriptLaunchSpec.Build(
            Entry(@"C:\work\build.ps1", workingDirectory: @"C:\work"),
            ["-Configuration", "Release"],
            @"C:\Program Files\PowerShell\7\pwsh.exe");

        Assert.Equal(
            [
                "-NoLogo", "-NoProfile", "-ExecutionPolicy", "RemoteSigned",
                "-File", @"C:\work\build.ps1", "-Configuration", "Release",
            ],
            plan.Arguments);
        Assert.Equal(@"C:\work", plan.WorkingDirectory);
        Assert.Equal(@"C:\Program Files\PowerShell\7\pwsh.exe", plan.Program);
    }

    [Fact]
    public void Build_DefaultPolicyPassesNoExecutionPolicy()
    {
        var plan = ScriptLaunchSpec.Build(
            Entry("build.ps1", policy: ScriptExecutionPolicy.Default),
            [],
            "pwsh.exe");

        Assert.DoesNotContain("-ExecutionPolicy", plan.Arguments);
    }

    [Fact]
    public void Build_LoadProfileAndKeepOpenChangeTheFlags()
    {
        var plan = ScriptLaunchSpec.Build(
            Entry("build.ps1", loadProfile: true, keepOpen: true, policy: ScriptExecutionPolicy.Bypass),
            [],
            "pwsh.exe");

        Assert.DoesNotContain("-NoProfile", plan.Arguments);
        Assert.Contains("-NoExit", plan.Arguments);
        Assert.Contains("Bypass", plan.Arguments);
    }

    [Fact]
    public void Build_FallsBackToTheScriptDirectoryThenInheritedDirectory()
    {
        var scriptPath = Path.Combine("work", "build.ps1");

        Assert.Equal("work", ScriptLaunchSpec.Build(Entry(scriptPath), [], "pwsh.exe").WorkingDirectory);

        var withoutDirectory = ScriptLaunchSpec.Build(
            Entry("build.ps1"),
            [],
            "pwsh.exe",
            inheritedWorkingDirectory: Path.Combine("inherited", "here"));

        Assert.Equal(Path.Combine("inherited", "here"), withoutDirectory.WorkingDirectory);
    }

    [Fact]
    public void Build_RejectsUnsupportedExtensionAndMissingShell()
    {
        Assert.Throws<ArgumentException>(() =>
            ScriptLaunchSpec.Build(Entry("build.bat"), [], "pwsh.exe"));

        Assert.Throws<ArgumentException>(() =>
            ScriptLaunchSpec.Build(Entry("build.ps1"), [], " "));
    }
}
