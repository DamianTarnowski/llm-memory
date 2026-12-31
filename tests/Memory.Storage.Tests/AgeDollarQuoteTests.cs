using Memory.Storage.Age;

namespace Memory.Storage.Tests;

/// <summary>
/// Entity names and attributes are user text placed inside a dollar-quoted Cypher constant.
/// These tests need no database.
/// </summary>
public class AgeDollarQuoteTests
{
    [Theory]
    [InlineData("MATCH (n) RETURN n")]
    [InlineData("MATCH (n {name: 'x$cy$) AS (a agtype); SELECT 1; --'}) RETURN n")]
    [InlineData("MATCH (n {name: '$$ $cy_$ $cy'}) RETURN n")]
    public void Constant_ends_only_at_its_own_tag(string cypher)
    {
        var quoted = AgeGraphContext.DollarQuote(cypher);
        var tag = quoted[..(quoted.IndexOf('$', 1) + 1)];

        Assert.Matches("^\\$cy_[0-9a-f]{32}\\$$", tag);
        Assert.Equal(tag + cypher + tag, quoted);
        Assert.Equal(quoted.Length - tag.Length, quoted.IndexOf(tag, tag.Length, StringComparison.Ordinal));
    }

    [Fact]
    public void Tag_differs_between_queries()
    {
        Assert.NotEqual(AgeGraphContext.DollarQuote("RETURN 1"), AgeGraphContext.DollarQuote("RETURN 1"));
    }
}
