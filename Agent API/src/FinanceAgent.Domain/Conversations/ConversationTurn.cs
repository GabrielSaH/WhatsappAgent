namespace FinanceAgent.Domain.Conversations;

/// <summary>Who authored a turn in the conversation.</summary>
public enum ConversationRole
{
    User,
    Assistant,
}

/// <summary>One message in a user's conversation history (short-term memory of the agent).</summary>
public sealed record ConversationTurn(ConversationRole Role, string Content, DateTimeOffset At);
