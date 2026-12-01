using FinanceAgent.Domain.Finance;

namespace FinanceAgent.Domain.Agent;

/// <summary>What the agent produced for one incoming message, plus diagnostics.</summary>
/// <param name="Text">Final reply text (post-processed, ready for WhatsApp).</param>
/// <param name="DataStatus">Whether the reply was grounded on the user's financial data.</param>
/// <param name="Elapsed">Total time spent producing the reply (data lookup + LLM).</param>
/// <param name="InputTokens">Prompt size in tokens, if the LLM reported it.</param>
/// <param name="OutputTokens">Generated tokens, if the LLM reported it.</param>
/// <param name="CachedInputTokens">Prompt tokens reused from the KV cache (not recomputed).</param>
/// <param name="IsFallback">True when the LLM failed and a canned apology was returned instead.</param>
/// <param name="IsOutOfScope">True when the message was not about finances and the standard refusal was sent.</param>
public sealed record AgentReply(
    string Text,
    FinancialDataStatus DataStatus,
    TimeSpan Elapsed,
    long? InputTokens = null,
    long? OutputTokens = null,
    bool IsFallback = false,
    long? CachedInputTokens = null,
    bool IsOutOfScope = false);
