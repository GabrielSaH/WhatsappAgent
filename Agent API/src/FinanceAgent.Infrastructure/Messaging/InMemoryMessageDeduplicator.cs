using System.Collections.Concurrent;
using FinanceAgent.Application.Abstractions;
using Microsoft.Extensions.Options;

namespace FinanceAgent.Infrastructure.Messaging;

/// <summary>Remembers message ids for a time window; expired ids are purged opportunistically.</summary>
internal sealed class InMemoryMessageDeduplicator(IOptions<QueueOptions> options, TimeProvider time) : IMessageDeduplicator
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _seen = new();
    private DateTimeOffset _nextPurge = DateTimeOffset.MinValue;

    public bool TryRegister(string messageId)
    {
        var now = time.GetUtcNow();
        var window = TimeSpan.FromMinutes(options.Value.DeduplicationWindowMinutes);

        if (now > _nextPurge)
        {
            foreach (var (id, seenAt) in _seen)
                if (now - seenAt > window) _seen.TryRemove(id, out _);
            _nextPurge = now.AddMinutes(1);
        }

        if (_seen.TryAdd(messageId, now)) return true;

        // Seen before: still a duplicate only if inside the window.
        if (_seen.TryGetValue(messageId, out var first) && now - first > window)
        {
            _seen[messageId] = now;
            return true;
        }
        return false;
    }
}
