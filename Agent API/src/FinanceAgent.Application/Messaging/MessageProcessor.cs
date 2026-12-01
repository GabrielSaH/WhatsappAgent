using FinanceAgent.Application.Abstractions;
using FinanceAgent.Application.Agent;
using FinanceAgent.Domain.Finance;
using FinanceAgent.Domain.Messaging;
using Microsoft.Extensions.Logging;

namespace FinanceAgent.Application.Messaging;

/// <summary>
/// Use case "answer a WhatsApp message". Called by the background worker for each queued message.
/// </summary>
public sealed partial class MessageProcessor(
    ITreasurerAgent agent,
    IWhatsAppGateway whatsApp,
    ILogger<MessageProcessor> logger) : IMessageProcessor
{
    public async Task ProcessAsync(IncomingMessage message, CancellationToken cancellationToken)
    {
        LogReceived(message.MessageId, message.UserId, message.Text.Length);

        var reply = await agent.ReplyAsync(message, cancellationToken);

        LogReplied(message.MessageId, reply.Elapsed.TotalSeconds, reply.InputTokens, reply.CachedInputTokens,
            reply.OutputTokens, reply.DataStatus, reply.IsFallback, reply.IsOutOfScope);

        try
        {
            await whatsApp.SendAsync(new OutgoingMessage(message.UserId, reply.Text, message.MessageId), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The HTTP client already retried (see Infrastructure). At this point the reply is lost;
            // a production system would persist it to a dead-letter store for later delivery.
            LogDeliveryFailed(ex, message.MessageId, message.UserId);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Processing message {MessageId} from {UserId} ({Length} chars)")]
    private partial void LogReceived(string messageId, string userId, int length);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Replied to {MessageId} in {Seconds:F1}s (prompt {InputTokens} tok of which {CachedTokens} cached, reply {OutputTokens} tok, data {DataStatus}, fallback {IsFallback}, outOfScope {IsOutOfScope})")]
    private partial void LogReplied(string messageId, double seconds, long? inputTokens, long? cachedTokens, long? outputTokens,
        FinancialDataStatus dataStatus, bool isFallback, bool isOutOfScope);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not deliver reply for {MessageId} to {UserId}")]
    private partial void LogDeliveryFailed(Exception ex, string messageId, string userId);
}
