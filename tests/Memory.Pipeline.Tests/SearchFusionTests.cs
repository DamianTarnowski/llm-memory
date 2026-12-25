using System.Text.Json;
using Memory.Domain;
using Memory.Pipeline.Search;

namespace Memory.Pipeline.Tests;

[Trait("Category", "Rank")]
public sealed class SearchFusionTests
{
    private static RankedHit Hit(NoteId id, int rank) =>
        new(id, "note", rank, Distance: 0, Related: [], FromVector: false, FromBm25: false);

    private static readonly NoteId A = new(new Guid("00000000-0000-0000-0000-000000000001"));
    private static readonly NoteId B = new(new Guid("00000000-0000-0000-0000-000000000002"));
    private static readonly NoteId C = new(new Guid("00000000-0000-0000-0000-000000000003"));

    [Fact]
    public void The_ranking_evidence_has_the_route_weights_even_if_another_source_is_off()
    {
        var weights = new RetrievalWeights(.5, 2, 0, .25);
        var note = Assert.Single(RrfFuser.Fuse([Hit(A, 2)], [Hit(A, 4)], [Hit(B, 1)], [Hit(A, 1)], 60, weights));
        var trace = Assert.IsType<SearchFusion>(note.Provenance!.Fusion);
        Assert.Equal(new SearchFusion(60, 2, 4, null, 1, .5, 2, 0, .25), trace);
        Assert.Equal(.5 / 62 + 2d / 64 + .25 / 61, note.Score, precision: 12);
        Assert.Equal(.5 / 62, note.Provenance.VectorScore, precision: 12);
        Assert.Equal(2d / 64, note.Provenance.Bm25Score, precision: 12);
        Assert.False(note.Provenance.FromGraph);
    }

    [Fact]
    public void A_full_text_boost_can_make_the_single_first_place_win()
    {
        var results = RrfFuser.Fuse([Hit(A, 1), Hit(B, 2)], [Hit(C, 1), Hit(B, 4)], [], [], 1,
            new RetrievalWeights(.25, 2, 1, 1));
        Assert.Equal([C, B, A], results.Select(hit => hit.NoteId));
        Assert.Equal(1d, results[0].Score);
    }

    [Fact]
    public void Two_second_places_beat_a_single_first_place()
    {
        var ranked = RrfFuser.Fuse(
            [Hit(A, 1), Hit(B, 2)], [Hit(C, 1), Hit(B, 2)], [], [], SearchFusion.DefaultK);

        Assert.Equal([B, A, C], ranked.Select(hit => hit.NoteId));
        Assert.Equal(2d / 62, ranked[0].Score, precision: 12);
        Assert.Equal(1d / 61, ranked[1].Score, precision: 12);
        Assert.Equal(new SearchFusion(60, 2, 2, null, null), ranked[0].Provenance!.Fusion);
    }

    [Fact]
    public void Equivalent_fractions_with_a_non_binary_weight_use_the_same_tie_break()
    {
        var weights = new RetrievalWeights(1.1, 1.1, 1.1, 1.1);
        var hits = RrfFuser.Fuse([Hit(B, 45), Hit(A, 10)], [Hit(B, 45), Hit(A, 10)], [Hit(B, 45)], [], 60, weights);
        Assert.Equal(hits[0].Score, hits[1].Score);
        Assert.Equal([A, B], hits.Select(hit => hit.NoteId));
    }

    [Fact]
    public void Direct_fusion_uses_the_same_weight_range_as_query_routing()
    {
        var input = new RetrievalWeights(-1, 3, double.NaN, double.PositiveInfinity);
        var note = Assert.Single(RrfFuser.Fuse([Hit(B, 1)], [Hit(A, 1)], [Hit(A, 2)], [Hit(A, 3)], 60, input));
        Assert.Equal(A, note.NoteId);
        Assert.Equal(new SearchFusion(60, null, 1, 2, 3, 0, 2, 1, 1), note.Provenance!.Fusion);
        Assert.Equal(2d / 61 + 1d / 62 + 1d / 63, note.Score, precision: 12);
    }

    [Fact]
    public void A_negative_constant_is_rejected_before_both_merges_including_fast_paths()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RrfFuser.Fuse([], [], [], [], -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => RrfFuser.MergeVectorStreams([[Hit(A, 1)]], -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => RrfFuser.MergeVectorStreams([[Hit(A, 1)], []], -1));
    }

    [Fact]
    public void Mathematically_equal_totals_do_not_gain_a_vote_from_rounding()
    {
        var ranked = RrfFuser.Fuse(
            [Hit(B, 36)], [Hit(A, 1), Hit(B, 36)], [], [Hit(A, 1), Hit(B, 36)], 69);
        Assert.Equal(2, ranked.Count);
        Assert.Equal(ranked[0].Score, ranked[1].Score);
        Assert.Equal(A, ranked[0].NoteId);
        Assert.Equal(1d / 35, ranked[1].Score);

        var variants = RrfFuser.MergeVectorStreams(
            [[Hit(B, 36), Hit(A, 1)], [Hit(A, 1), Hit(B, 36)], [Hit(B, 36)]], 69);
        Assert.Equal([A, B], variants.Select(hit => hit.NoteId));
    }

    [Fact]
    public void Text_and_image_keep_separate_votes_and_a_backward_compatible_vector_score()
    {
        var hit = Assert.Single(RrfFuser.Fuse(
            [Hit(A, 4)], [Hit(A, 2)], [Hit(A, 3)], [Hit(A, 1)], 20));

        var p = Assert.IsType<SearchHitProvenance>(hit.Provenance);
        var evidence = Assert.IsType<SearchFusion>(p.Fusion);
        Assert.Equal(new SearchFusion(20, 4, 2, 3, 1), evidence);
        Assert.Equal(1d / 24 + 1d / 22 + 1d / 23 + 1d / 21, evidence.Score, precision: 12);
        Assert.Equal(hit.Score, evidence.Score);
        Assert.True(p.FromVector);
        Assert.Equal(1d / 21, p.VectorScore, precision: 12);

        var reranked = p with { RerankerScore = .8 };
        var json = JsonSerializer.SerializeToElement(reranked, JsonSerializerOptions.Web);
        Assert.Equal(.8, json.GetProperty("rerankerScore").GetDouble());
        var fusion = json.GetProperty("fusion");
        Assert.Equal(1, fusion.GetProperty("imageRank").GetInt32());
        Assert.Equal(4, fusion.GetProperty("textVectorRank").GetInt32());
        Assert.Equal(hit.Score, fusion.GetProperty("score").GetDouble());
        Assert.Equal(reranked, json.Deserialize<SearchHitProvenance>(JsonSerializerOptions.Web));
    }

    [Fact]
    public void An_image_hit_is_not_a_text_hit()
    {
        var hit = Assert.Single(RrfFuser.Fuse([], [], [], [Hit(A, 1)], 60));
        Assert.Equal(new SearchFusion(60, null, null, null, 1), hit.Provenance!.Fusion);
        Assert.True(hit.Provenance.FromVector);
        Assert.Equal(1d / 61, hit.Provenance.VectorScore);
    }

    [Fact]
    public void A_note_cannot_vote_twice_in_one_stream_even_out_of_order()
    {
        var ranked = RrfFuser.Fuse(
            [Hit(A, 7), Hit(B, 1), Hit(A, 2)], [], [], [Hit(B, 5), Hit(B, 1), Hit(B, 8)], 60);

        Assert.Equal(2, ranked.Count);
        Assert.Equal(B, ranked[0].NoteId);
        Assert.Equal(2d / 61, ranked[0].Score, precision: 12);
        Assert.Equal(1d / 62, ranked[1].Score, precision: 12);
        Assert.Equal(2, ranked[1].Provenance!.Fusion!.TextVectorRank);
    }

    [Fact]
    public void Variant_order_and_duplicate_rows_do_not_break_ties()
    {
        List<RankedHit> one = [Hit(B, 1), Hit(B, 5)];
        List<RankedHit> two = [Hit(A, 1)];
        foreach (var list in new[] { RrfFuser.MergeVectorStreams([one, two], 60),
                                      RrfFuser.MergeVectorStreams([two, one], 60) })
        {
            Assert.Equal([A, B], list.Select(hit => hit.NoteId));
            Assert.Equal([1, 2], list.Select(hit => hit.Rank));
        }

        var raw = RrfFuser.Fuse([Hit(C, 1)], [], [Hit(A, 1)], [], 60);
        Assert.Equal([A, C], raw.Select(hit => hit.NoteId));
    }

    [Fact]
    public void A_sparse_single_variant_and_an_empty_second_variant_agree()
    {
        Assert.Empty(RrfFuser.MergeVectorStreams([], 60));
        List<RankedHit> single = [Hit(B, 3), Hit(C, 0), Hit(A, 1), Hit(A, 2), Hit(C, -5)];
        var solo = RrfFuser.MergeVectorStreams([single], 60);
        var withEmpty = RrfFuser.MergeVectorStreams([single, []], 60);
        Assert.Equal([A, B], solo.Select(hit => hit.NoteId));
        Assert.Equal([1, 2], solo.Select(hit => hit.Rank));
        Assert.Equal(solo, withEmpty);
        Assert.Equal(5, single.Count);
        Assert.Empty(RrfFuser.Fuse([Hit(C, 0)], [], [], [Hit(A, -1)], 60));
    }

    [Fact]
    public void Graph_links_are_kept_when_the_first_retriever_has_no_entities()
    {
        var entity = new EntityId(Guid.NewGuid());
        var graph = Hit(A, 2) with { Related = [entity] };
        var hit = Assert.Single(RrfFuser.Fuse([Hit(A, 1)], [], [graph], [], 60));
        Assert.Equal(entity, Assert.Single(hit.RelatedEntities));
    }

    [Fact]
    public void All_four_source_combinations_match_an_independent_sum()
    {
        int[] ranks = [1, 2, 3, 4];
        foreach (var k in new[] { 1, 60, 100, int.MaxValue })
        {
            for (var mask = 1; mask < 16; mask++)
            {
                List<RankedHit> Hits(int source) =>
                    (mask & 1 << source) != 0 ? [Hit(A, ranks[source])] : [];
                var expected = ranks.Where((_, i) => (mask & 1 << i) != 0)
                    .Sum(rank => 1d / (k + (long)rank));
                var hit = Assert.Single(RrfFuser.Fuse(Hits(0), Hits(1), Hits(2), Hits(3), k));
                Assert.Equal(expected, hit.Score, precision: 14);
                Assert.Equal(hit.Score, hit.Provenance!.Fusion!.Score);
            }
        }
    }
}
