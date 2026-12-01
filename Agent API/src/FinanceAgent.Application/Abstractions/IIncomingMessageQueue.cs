using FinanceAgent.Domain.Messaging;

namespace FinanceAgent.Application.Abstractions;

/// <summary>
/// Buffer between the HTTP webhook (fast, must answer in milliseconds) and the LLM (slow, seconds).
/// The webhook enqueues; a background worker dequeues and processes one message at a time.
/// </summary>
public interface IIncomingMessageQueue
{
    /// <summary>Returns false when the queue is full (the API then answers 503 so the bot can retry later).</summary>
    bool TryEnqueue(IncomingMessage message);

    IAsyncEnumerable<IncomingMessage> ReadAllAsync(CancellationToken cancellationToken);

    int Count { get; }
}
