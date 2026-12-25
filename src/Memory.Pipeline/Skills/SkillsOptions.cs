using Memory.Domain;

namespace Memory.Pipeline.Skills;

/// <summary>
/// Configuration for the skills subsystem. Harvesting and synthesis are opt-in.
/// </summary>
public sealed class SkillsOptions
{
    public const string SectionName = "Skills";

    public bool Enabled { get; set; }

    /// <summary>
    /// How autonomous synthesis output is published. Applies to SYNTHESIZED skills
    /// only — explicit saves (<c>save_skill publish:true</c>) always publish directly;
    /// they are audited separately and retained as numbered versions.
    /// </summary>
    public AiAutomationMode AutomationMode { get; set; } = AiAutomationMode.Suggest;

    /// <summary>Disable vector reads and writes for an entirely text-based skill library.</summary>
    public bool UseEmbeddings { get; set; } = true;

    public SkillsSecurityOptions Security { get; set; } = new();

    public SkillSynthesisOptions Synthesis { get; set; } = new();
}

public sealed class SkillSynthesisOptions
{
    /// <summary>Sessions below this heuristic signal score are skipped without any LLM cost.</summary>
    public double MinSignalScore { get; set; } = 0.5;

    /// <summary>Cap per synthesis run — the primary cost control.</summary>
    public int MaxSessionsPerRun { get; set; } = 5;

    /// <summary>Cheap model for the Reflector / Curator / quality judge (ChatOptions.ModelId override).</summary>
    public string? ReflectorModelOverride { get; set; }

    /// <summary>Optional model override for the Drafter; null = default chat model.</summary>
    public string? DrafterModelOverride { get; set; }
}

public sealed class SkillsSecurityOptions
{
    /// <summary>
    /// When true (default), skills whose provenance includes untrusted web/tool
    /// content remain private suggestions, even in AutoExecute mode. Settable —
    /// secure default, owner's choice wins.
    /// </summary>
    public bool UntrustedInputForcesReview { get; set; } = true;
}
