namespace Memory.Domain;

public sealed record SkillHarvestAccepted(Guid SessionId, int Redactions);
public sealed record SkillHarvestDuplicate(int Redactions);
public sealed record SkillHarvestValidationError(string Error);
public sealed record SkillHarvestPayloadTooLarge(int MaxBytes);

/// <summary>
/// C# 15 discriminated union describing the exact intake outcome of a harvested agent session.
/// Consumed exhaustively in Memory.Api (CS8509 enforced as error).
/// </summary>
public union SkillHarvestOutcome(
    SkillHarvestAccepted,
    SkillHarvestDuplicate,
    SkillHarvestValidationError,
    SkillHarvestPayloadTooLarge);
