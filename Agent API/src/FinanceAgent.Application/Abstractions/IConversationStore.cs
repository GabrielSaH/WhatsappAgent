using FinanceAgent.Domain.Conversations;

namespace FinanceAgent.Application.Abstractions;

/// <summary>Short-term memory: the recent messages exchanged with each user.</summary>
public interface IConversationStore
{
    /// <summary>Returns the most recent turns, oldest first. At most <paramref name="maxTurns"/> items.</summary>
    Task<IReadOnlyList<ConversationTurn>> GetRecentAsync(string userId, int maxTurns, CancellationToken cancellationToken);

    Task AppendAsync(string userId, IEnumerable<ConversationTurn> turns, CancellationToken cancellationToken);

    Task ClearAsync(string userId, CancellationToken cancellationToken);
}
