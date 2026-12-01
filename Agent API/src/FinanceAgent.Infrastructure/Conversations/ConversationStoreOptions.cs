using System.ComponentModel.DataAnnotations;

namespace FinanceAgent.Infrastructure.Conversations;

/// <summary>Bound from the "Conversations" section.</summary>
public sealed class ConversationStoreOptions
{
    public const string SectionName = "Conversations";

    /// <summary>Messages kept per user (the agent only sends the last Agent:MaxHistoryMessages to the model).</summary>
    [Range(2, 1000)]
    public int MaxStoredMessages { get; set; } = 40;

    /// <summary>A conversation idle for longer than this is forgotten (new subject, fresh context).</summary>
    [Range(1, 10080)]
    public int IdleExpirationMinutes { get; set; } = 120;
}
