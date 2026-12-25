using System.Text.Json;
using Memory.Domain;
using Memory.Pipeline;

namespace Memory.Api.Tests;

public sealed class SearchReplyTests
{
    [Fact]
    public void Http_shape_keeps_ids_flat_and_distinguishes_two_embedding_sources()
    {
        var note = new NoteId(Guid.NewGuid());
        var entity = new EntityId(Guid.NewGuid());
        var fusion = new SearchFusion(60, 2, null, null, 1);
        var provenance = new SearchHitProvenance(true, false, false, 1d / 61, 0, 0, null)
        {
            Fusion = fusion
        };
        SearchHit hit = new(note, "Collection desk", fusion.Score, [entity], provenance);
        var result = new SearchResult([hit], 3) { Budget = new(50, 36, 2) };
        var body = JsonSerializer.SerializeToElement(SearchReply.From(result), JsonSerializerOptions.Web);

        Assert.Equal(3, body.GetProperty("totalCandidates").GetInt32());
        Assert.False(body.GetProperty("abstain").GetBoolean());
        Assert.Equal(2, body.GetProperty("budget").GetProperty("skippedNotes").GetInt32());
        var row = Assert.Single(body.GetProperty("hits").EnumerateArray());
        Assert.Equal(note.Value, row.GetProperty("noteId").GetGuid());
        Assert.Equal(entity.Value, Assert.Single(row.GetProperty("relatedEntityIds").EnumerateArray()).GetGuid());
        var p = row.GetProperty("provenance");
        Assert.True(p.GetProperty("fromVector").GetBoolean());
        Assert.False(p.GetProperty("fromBm25").GetBoolean());
        Assert.Equal(1d / 61, p.GetProperty("vectorScore").GetDouble());
        var votes = p.GetProperty("fusion");
        Assert.Equal(1, votes.GetProperty("imageRank").GetInt32());
        Assert.Equal(2, votes.GetProperty("textVectorRank").GetInt32());
        Assert.Equal(1d / 61 + 1d / 62, votes.GetProperty("score").GetDouble(), precision: 12);

        var client = body.Deserialize<Memory.Web.SearchResultDto>(JsonSerializerOptions.Web)!;
        Assert.Equal(result.Budget, client.Budget);
        Assert.Equal(fusion, Assert.Single(client.Hits).Provenance!.Fusion);
        Assert.Equal(note.Value, client.Hits[0].NoteId);
    }

    [Fact]
    public void Abstention_never_returns_suppressed_notes()
    {
        var hit = new SearchHit(new NoteId(Guid.NewGuid()), "A note", .7, []);
        var reply = SearchReply.From(new SearchResult([hit], 1, Abstain: true, AbstainReason: "No match"));
        var client = JsonSerializer.SerializeToElement(reply, JsonSerializerOptions.Web)
            .Deserialize<Memory.Web.SearchResultDto>(JsonSerializerOptions.Web)!;
        Assert.True(client.Abstain);
        Assert.Equal("No match", client.AbstainReason);
        Assert.Empty(client.Hits);
        Assert.Equal(1, client.TotalCandidates);
    }

    [Fact]
    public void A_hit_without_provenance_still_serializes()
    {
        var hit = new SearchHit(new NoteId(Guid.NewGuid()), "A note", .7, []);
        var body = JsonSerializer.SerializeToElement(
            SearchReply.From(new SearchResult([hit], 1)), JsonSerializerOptions.Web);

        Assert.Equal(JsonValueKind.Null, body.GetProperty("budget").ValueKind);
        var row = Assert.Single(body.GetProperty("hits").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("provenance").ValueKind);
        Assert.Equal("A note", row.GetProperty("content").GetString());
        Assert.Empty(row.GetProperty("relatedEntityIds").EnumerateArray());
    }

    [Fact]
    public void The_browser_receives_router_weights_and_budget_in_the_same_reply()
    {
        var route = QueryRoute.Default(new SearchRequest("trip")) with
        {
            StandaloneQuery = "night ferry", Bm25Weight = 1.5, UseGraph = false
        };
        var fusion = new SearchFusion(60, null, 2, null, null, FullTextWeight: 1.5);
        var provenance = new SearchHitProvenance(false, true, false, 0, fusion.Score, 0, null)
        {
            Fusion = fusion
        };
        var hit = new SearchHit(new NoteId(Guid.NewGuid()), "Pier 12", fusion.Score, [], provenance);
        var result = new SearchResult([hit], 3, Route: route.ToTrace("trip", ["night ferry"]))
        {
            Budget = new(70, 34, 2)
        };
        var client = JsonSerializer.SerializeToElement(SearchReply.From(result), JsonSerializerOptions.Web)
            .Deserialize<Memory.Web.SearchResultDto>(JsonSerializerOptions.Web)!;
        Assert.Equal("night ferry", client.Route!.StandaloneQuery);
        Assert.Equal(1.5, client.Route.Bm25Weight);
        Assert.False(client.Route.UseGraph);
        Assert.Equal(result.Budget, client.Budget);
        Assert.Equal(1.5 / 62, Assert.Single(client.Hits).Provenance!.Fusion!.Score, precision: 12);
    }
}
