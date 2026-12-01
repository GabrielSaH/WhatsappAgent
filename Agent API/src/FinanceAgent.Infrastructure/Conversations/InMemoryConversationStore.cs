using System.Collections.Concurrent;
using FinanceAgent.Application.Abstractions;
using FinanceAgent.Domain.Conversations;
using Microsoft.Extensions.Options;

namespace FinanceAgent.Infrastructure.Conversations;

/// <summary>
/// Process-local conversation memory. Simple and fast, but lost on restart and not shared between instances.
/// Swap for a Redis/SQL implementation of <see cref="IConversationStore"/> when that matters.
/// </summary>
internal sealed class InMemoryConversationStore(IOptions<ConversationStoreOptions> options, TimeProvider time) : IConversationStore
{
    private sealed class Conversation
    {
        public readonly List<ConversationTurn> Turns = [];
        public DateTimeOffset LastActivity;
    }

    private readonly ConcurrentDictionary<string, Conversation> _conversations = new();

    public Task<IReadOnlyList<ConversationTurn>> GetRecentAsync(string userId, int maxTurns, CancellationToken cancellationToken)
    {
        if (maxTurns <= 0 || !_conversations.TryGetValue(userId, out var c))
            return Task.FromResult<IReadOnlyList<ConversationTurn>>([]);

        lock (c)
        {
            if (IsExpired(c))
            {
                _conversations.TryRemove(userId, out _);
                return Task.FromResult<IReadOnlyList<ConversationTurn>>([]);
            }

            var take = Math.Min(maxTurns, c.Turns.Count);
            // Never start the window with an assistant message: chat templates expect user first.
            var skip = c.Turns.Count - take;
            while (skip < c.Turns.Count && c.Turns[skip].Role != ConversationRole.User) skip++;
            return Task.FromResult<IReadOnlyList<ConversationTurn>>(c.Turns.Skip(skip).ToArray());
        }
    }

    public Task AppendAsync(string userId, IEnumerable<ConversationTurn> turns, CancellationToken cancellationToken)
    {
        var c = _conversations.GetOrAdd(userId, _ => new Conversation());
        lock (c)
        {
            if (IsExpired(c)) c.Turns.Clear();
            c.Turns.AddRange(turns);
            var excess = c.Turns.Count - options.Value.MaxStoredMessages;
            if (excess > 0) c.Turns.RemoveRange(0, excess);
            c.LastActivity = time.GetUtcNow();
        }
        return Task.CompletedTask;
    }

    public Task ClearAsync(string userId, CancellationToken cancellationToken)
    {
        _conversations.TryRemove(userId, out _);
        return Task.CompletedTask;
    }

    private bool IsExpired(Conversation c) =>
        c.Turns.Count > 0 && time.GetUtcNow() - c.LastActivity > TimeSpan.FromMinutes(options.Value.IdleExpirationMinutes);
}
