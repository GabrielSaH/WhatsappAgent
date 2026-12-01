using FinanceAgent.Domain.Messaging;

namespace FinanceAgent.Application.Abstractions;

/// <summary>Port to the existing WhatsApp bot API, used to deliver the agent's replies.</summary>
public interface IWhatsAppGateway
{
    Task SendAsync(OutgoingMessage message, CancellationToken cancellationToken);
}
