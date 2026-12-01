using System.Collections.Concurrent;
using FinanceAgent.Application.Abstractions;
using FinanceAgent.Domain.Messaging;
using Microsoft.Extensions.Logging;

namespace FinanceAgent.Infrastructure.WhatsApp;

/// <summary>A delivered reply, as recorded by the dev outbox.</summary>
public sealed record OutboxEntry(DateTimeOffset At, OutgoingMessage Message);

/// <summary>
/// Development stand-in for the WhatsApp bot: replies are logged and kept in memory (last 100)
/// so the full asynchronous flow can be demonstrated without a phone.
/// </summary>
public sealed partial class DevOutboxWhatsAppGateway(TimeProvider time, ILogger<DevOutboxWhatsAppGateway> logger) : IWhatsAppGateway
{
    private const int Capacity = 100;
    private readonly ConcurrentQueue<OutboxEntry> _sent = new();

    public IReadOnlyCollection<OutboxEntry> Sent => _sent.ToArray();

    public Task SendAsync(OutgoingMessage message, CancellationToken cancellationToken)
    {
        _sent.Enqueue(new OutboxEntry(time.GetUtcNow(), message));
        while (_sent.Count > Capacity) _sent.TryDequeue(out _);
        LogOutbox(message.To, message.Text);
        return Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "[DEV OUTBOX] → {To}:\n{Text}")]
    private partial void LogOutbox(string to, string text);
}
