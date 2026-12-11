using WinMux.Core.Scripts;

namespace WinMux.Tests.Scripts;

public sealed class UncPathPolicyTests
{
    [Theory]
    [InlineData(@"\\server\share\script.ps1", true)]
    [InlineData(@"\\server\share", true)]
    [InlineData("//server/share/script.ps1", true)]
    [InlineData(@"  \\server\share", true)]
    [InlineData(@"C:\work\script.ps1", false)]
    [InlineData(@"C:\work", false)]
    [InlineData("script.ps1", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsUnc_DetectsLeadingDoubleSlash(string? path, bool expected) =>
        Assert.Equal(expected, UncPathPolicy.IsUnc(path));

    [Fact]
    public void DescribeWorkingDirectory_WarnsForUncAndIsSilentOtherwise()
    {
        Assert.NotNull(UncPathPolicy.DescribeWorkingDirectory(@"\\files\share\build"));
        Assert.Contains("UNC", UncPathPolicy.DescribeWorkingDirectory(@"\\files\share\build")!);

        Assert.Null(UncPathPolicy.DescribeWorkingDirectory(@"C:\work"));
        Assert.Null(UncPathPolicy.DescribeWorkingDirectory(null));
    }
}
