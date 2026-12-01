using FinanceAgent.Domain.Messaging;

namespace FinanceAgent.Application.Messaging;

/// <summary>End-to-end handling of one WhatsApp message: agent reply → delivery through the bot API.</summary>
public interface IMessageProcessor
{
    Task ProcessAsync(IncomingMessage message, CancellationToken cancellationToken);
}
