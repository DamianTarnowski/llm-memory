#if KOMBAJN
using Kombajn.AI;
using Ziarno;

namespace Memory.Api;

/// <summary>
/// Bridges Ziarno LLM usage records into Kombajn.AI's external call ledger
/// (metadata, tokens, and duration only — never prompt/memory contents).
/// </summary>
public sealed class KombajnAiUsageBridge(KombajnAiLedger ledger) : ILlmUsageSink
{
    public ValueTask RecordAsync(LlmUsageRecord record, CancellationToken cancellationToken)
    {
        if (!record.Success && record.Error == LlmErrorKind.BudgetExceeded)
            return ValueTask.CompletedTask;

        return ledger.RecordExternalAsync(new KombajnAiExternalCall
        {
            Operation = record.Operation,
            Provider = record.Provider,
            RequestModel = record.Model,
            ResponseModel = record.ProviderModelId,
            Outcome = record.Success
                ? KombajnAiExternalOutcome.Completed
                : record.Operation == "abandoned" && record.Error is null
                    ? KombajnAiExternalOutcome.Cancelled
                    : KombajnAiExternalOutcome.Failed,
            ErrorKind = record.Error?.ToString(),
            Streaming = record.Streaming,
            InputTokens = record.InputTokens,
            OutputTokens = record.OutputTokens,
            CachedInputTokens = record.CachedInputTokens,
            ReasoningTokens = record.ReasoningTokens,
            UsageSource = record.TokenSource switch
            {
                UsageTokenSource.Provider => KombajnAiUsageSource.Provider,
                UsageTokenSource.Estimate or UsageTokenSource.Mixed => KombajnAiUsageSource.Estimated,
                _ => KombajnAiUsageSource.Unknown,
            },
            Duration = record.Duration,
            CompletedAt = record.Timestamp == default ? null : record.Timestamp,
            AppOperationId = record.AiOperation?.Id,
        });
    }
}
#endif
