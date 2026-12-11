using WinMux.Core.Scripts;

namespace WinMux.Tests.Scripts;

public sealed class ScriptIdTests
{
    [Theory]
    [InlineData("build")]
    [InlineData("nightly-build")]
    [InlineData("build-2")]
    [InlineData("a")]
    public void Create_AcceptsStableAsciiIds(string value)
    {
        var id = ScriptId.Create(value);

        Assert.True(id.IsValid);
        Assert.Equal(value, id.Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("-leading")]
    [InlineData("trailing-")]
    [InlineData("double--hyphen")]
    [InlineData("with space")]
    [InlineData("with:colon")]
    [InlineData("构建")]
    public void Create_RejectsValuesTheCliCannotCarry(string value) =>
        Assert.Throws<ArgumentException>(() => ScriptId.Create(value));

    [Fact]
    public void Create_NormalizesToLowercase() =>
        Assert.Equal("upper", ScriptId.Create("UPPER").Value);

    [Fact]
    public void Create_RejectsOverlongIds() =>
        Assert.Throws<ArgumentException>(() => ScriptId.Create(new string('a', ScriptId.MaximumLength + 1)));

    [Fact]
    public void TryCreate_ReturnsFalseWithoutThrowing()
    {
        Assert.False(ScriptId.TryCreate("构建", out var id));
        Assert.False(id.IsValid);
    }

    [Theory]
    [InlineData("Nightly Build", "nightly-build")]
    [InlineData("  Build  ", "build")]
    [InlineData("构建", "script")]
    [InlineData("a___b", "a-b")]
    public void Make_ProducesAnAsciiCandidate(string name, string expected) =>
        Assert.Equal(expected, ScriptId.Make(name));

    [Fact]
    public void Default_HasNoValue()
    {
        ScriptId id = default;

        Assert.False(id.IsValid);
        Assert.Throws<InvalidOperationException>(() => _ = id.Value);
    }
}
