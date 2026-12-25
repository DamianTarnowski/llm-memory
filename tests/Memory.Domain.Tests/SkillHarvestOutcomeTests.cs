using Memory.Domain;

namespace Memory.Domain.Tests;

public sealed class SkillHarvestOutcomeTests
{
    [Fact]
    public void Union_dispatches_all_four_cases_exhaustively()
    {
        var id = Guid.NewGuid();
        SkillHarvestOutcome[] outcomes =
        [
            new SkillHarvestAccepted(id, 2),
            new SkillHarvestDuplicate(1),
            new SkillHarvestValidationError("empty"),
            new SkillHarvestPayloadTooLarge(10_485_760),
        ];

        var labels = outcomes.Select(o => o switch
        {
            SkillHarvestAccepted a => $"accepted:{a.SessionId}:{a.Redactions}",
            SkillHarvestDuplicate d => $"duplicate:{d.Redactions}",
            SkillHarvestValidationError e => $"invalid:{e.Error}",
            SkillHarvestPayloadTooLarge p => $"too_large:{p.MaxBytes}",
        }).ToArray();

        Assert.Equal($"accepted:{id}:2", labels[0]);
        Assert.Equal("duplicate:1", labels[1]);
        Assert.Equal("invalid:empty", labels[2]);
        Assert.Equal("too_large:10485760", labels[3]);
    }
}
