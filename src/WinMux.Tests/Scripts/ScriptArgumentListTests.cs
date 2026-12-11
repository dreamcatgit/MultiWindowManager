using WinMux.Core.Scripts;

namespace WinMux.Tests.Scripts;

public sealed class ScriptArgumentListTests
{
    [Fact]
    public void Parse_SplitsOnWhitespaceAndKeepsQuotedGroups()
    {
        var arguments = ScriptArgumentList.Parse("""-Configuration "Release Preview" -Verbose""");

        Assert.Equal(["-Configuration", "Release Preview", "-Verbose"], arguments);
    }

    [Fact]
    public void Parse_KeepsEmptyQuotedArguments()
    {
        Assert.Equal([""], ScriptArgumentList.Parse("\"\""));
        Assert.Equal(["a", "", "b"], ScriptArgumentList.Parse("""a "" b"""));
    }

    [Fact]
    public void Parse_TreatsSingleQuotesAsOrdinaryCharacters()
    {
        Assert.Equal(["'a", "b'"], ScriptArgumentList.Parse("'a b'"));
    }

    [Fact]
    public void Parse_HandlesEscapedQuotes()
    {
        Assert.Equal(["say \"hi\""], ScriptArgumentList.Parse("\"say \\\"hi\\\"\""));
    }

    [Fact]
    public void Parse_HandlesTrailingBackslashes()
    {
        Assert.Equal([@"C:\work\"], ScriptArgumentList.Parse("\"C:\\work\\\\\""));
    }

    [Fact]
    public void Format_QuotesOnlyWhenRequired()
    {
        Assert.Equal("plain", ScriptArgumentList.Format(["plain"]));
        Assert.Equal("\"two words\"", ScriptArgumentList.Format(["two words"]));
        Assert.Equal("\"\"", ScriptArgumentList.Format([""]));
        Assert.Equal("\"a \\\"b\\\"\"", ScriptArgumentList.Format(["a \"b\""]));
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("two words")]
    [InlineData("")]
    [InlineData(@"C:\work\")]
    [InlineData(@"C:\Program Files\My App\")]
    [InlineData("say \"hi\"")]
    public void FormatThenParse_RoundTrips(string value) =>
        Assert.Equal([value], ScriptArgumentList.Parse(ScriptArgumentList.Format([value])));

    [Fact]
    public void Parse_EmptyInputReturnsNoArguments()
    {
        Assert.Empty(ScriptArgumentList.Parse(null));
        Assert.Empty(ScriptArgumentList.Parse("   "));
    }
}
