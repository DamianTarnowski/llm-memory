namespace Memory.Pipeline.Tests;

public sealed class EvidenceServiceTests
{
    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(null)]
    public void RejectsEmptyQueries(string? query)
    {
        Assert.NotNull(EvidenceService.Validate(new(query!)));
    }

    [Fact]
    public void RejectsInvalidLimitsAndUnknownModesBeforeDoingAnyWork()
    {
        Assert.NotNull(EvidenceService.Validate(new(new string('x', 513))));
        Assert.NotNull(EvidenceService.Validate(new("term", 255)));
        Assert.NotNull(EvidenceService.Validate(new("term", 32769)));
        Assert.NotNull(EvidenceService.Validate(new("term", MaxResults: 0)));
        Assert.NotNull(EvidenceService.Validate(new("term", MaxResults: 11)));
        Assert.NotNull(EvidenceService.Validate(new("term", Mode: "auto")));
        Assert.Null(EvidenceService.Validate(new("term", 256, 1)));
        Assert.Null(EvidenceService.Validate(new("term", 32768, 10, "hybrid")));
    }

    [Fact]
    public void TextRouteDisablesAllRemoteRetrieversAndModelStages()
    {
        var search = EvidenceService.ToSearch(new("night ferry"));
        var route = Assert.IsType<QueryRoute>(search.RouteOverride);
        Assert.True(route.UseBm25Search);
        Assert.False(route.UseVectorSearch);
        Assert.False(route.UseGraph);
        Assert.False(route.UseQueryExpansion);
        Assert.False(route.UseReranker);
        Assert.False(route.UseImageSearch);
        Assert.Null(EvidenceService.ToSearch(new("night ferry", Mode: "hybrid")).RouteOverride);
    }
}
