using Memory.Domain;
using Memory.Pipeline.Search;

namespace Memory.Pipeline.Tests;

[Trait("Category", "Rank")]
public sealed class SearchWindowTests
{
    private static SearchHit Note(string text, double score = .04) =>
        new(new NoteId(Guid.NewGuid()), text, score, []);

    private static SearchResult Select(
        SearchHit[] hits, int? budget, int max = 10, bool abstain = false) =>
        SearchWindow.Select(hits, hits.Length, new SearchRequest("trip", MaxResults: max, MaxTokens: budget),
            new AbstentionOptions { Enabled = abstain, MinFusedScore = .025, MinTopScore = .20 });

    [Fact]
    public void The_estimate_includes_per_note_overhead()
    {
        Assert.Equal(32, SearchWindow.Estimate(""));
        Assert.Equal(33, SearchWindow.Estimate("one"));
        Assert.Equal(34, SearchWindow.Estimate("four"));
        Assert.Equal(42, SearchWindow.Estimate(new string('x', 38)));
    }

    [Fact]
    public void A_large_first_hit_cannot_consume_more_than_the_estimated_limit()
    {
        var big = Note(new string('x', 300));
        var small = Note("map");
        var result = Select([big, small, Note("bus")], budget: 33, max: 1);

        Assert.Equal(small, Assert.Single(result.Hits));
        Assert.Equal(new SearchBudget(33, 33, 1), result.Budget);
        Assert.Equal(3, result.TotalCandidates);
        Assert.False(result.Abstain);
    }

    [Fact]
    public void Keep_the_order_of_whole_notes_that_fit_including_an_exact_fit()
    {
        var first = Note("map");
        var second = Note("bus");
        var hits = new[] { first, Note("train"), second, Note("cab") };
        var result = Select(hits, budget: 66);
        Assert.Equal([first, second], result.Hits);
        Assert.Equal(new SearchBudget(66, 66, 2), result.Budget);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-1)]
    public void Without_a_positive_budget_keep_the_original_result_limit(int? budget)
    {
        var first = Note("train");
        var result = Select([first, Note("map")], budget, max: 1);
        Assert.Equal(first, Assert.Single(result.Hits));
        Assert.Null(result.Budget);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_budget_too_small_for_even_one_note_returns_no_text(bool abstain)
    {
        var result = Select([Note("train"), Note("map")], 32, abstain: abstain);
        Assert.Empty(result.Hits);
        Assert.Equal(new SearchBudget(32, 0, 2), result.Budget);
        Assert.True(result.Abstain);
        Assert.Contains("budget", result.AbstainReason);
    }

    [Fact]
    public void Confidence_uses_the_first_note_actually_selected()
    {
        var low = Note("bus", .005) with { Provenance = new SearchHitProvenance(true, false, false, .005, 0, 0, .08) };
        var retrieval = Select([Note("train"), low], budget: 33, abstain: true);
        Assert.True(retrieval.Abstain);
        Assert.Empty(retrieval.Hits);
        Assert.Equal(new SearchBudget(33, 0, 1), retrieval.Budget);

        var reranked = low with { Provenance = new SearchHitProvenance(true, false, false, .005, 0, 0, .82) };
        var accepted = Select([Note("train"), reranked], budget: 33, abstain: true);
        Assert.False(accepted.Abstain);
        Assert.Equal(reranked, Assert.Single(accepted.Hits));
        Assert.Equal(new SearchBudget(33, 33, 1), accepted.Budget);
    }

    [Fact]
    public void An_unreranked_single_source_match_preserves_the_route_policy()
    {
        var match = Note("bus", 1d / 61);
        var result = Select([match], 33, abstain: true);
        Assert.False(result.Abstain);
        Assert.Equal(match, Assert.Single(result.Hits));
    }

    [Fact]
    public void Budget_is_optional_in_web_json()
    {
        var options = System.Text.Json.JsonSerializerOptions.Web;
        var packed = Select([Note("train"), Note("bus")], budget: 33);
        var json = System.Text.Json.JsonSerializer.Serialize(packed, options);
        var restored = System.Text.Json.JsonSerializer.Deserialize<SearchResult>(json, options);
        Assert.Equal(new SearchBudget(33, 33, 1), restored!.Budget);
        Assert.Equal("bus", Assert.Single(restored.Hits).Content);
        var previous = System.Text.Json.JsonSerializer.Deserialize<SearchResult>(
            """{"totalCandidates":0,"hits":[],"abstain":false}""", options);
        Assert.Null(previous!.Budget);
    }

    [Fact]
    public void Cost_remains_within_limit_for_every_prefix_of_a_small_budget()
    {
        var hits = Enumerable.Range(1, 200).Select(i => Note(new string('a', i * 5 % 133 + 1))).ToArray();
        for (var budget = 1; budget <= 700; budget++)
        {
            var result = Select(hits, budget);
            var expected = result.Hits.Sum(hit => 32 + (int)Math.Ceiling(hit.Content.Length / 3.8));
            Assert.InRange(expected, 0, budget);
            Assert.InRange(result.Hits.Count, 0, 10);
            Assert.Equal(expected, result.Budget!.EstimatedTokens);
            Assert.Equal(result.Hits.Count, result.Hits.Select(x => x.NoteId).Distinct().Count());
        }
    }
}
