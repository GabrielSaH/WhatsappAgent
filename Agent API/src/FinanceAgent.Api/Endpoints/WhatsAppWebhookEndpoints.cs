using FinanceAgent.Api.Contracts;
using FinanceAgent.Api.Security;
using FinanceAgent.Application.Abstractions;
using FinanceAgent.Domain.Messaging;
using Microsoft.AspNetCore.Http.HttpResults;

namespace FinanceAgent.Api.Endpoints;

/// <summary>Inbound side of the WhatsApp integration: the bot calls this for every user message.</summary>
public static class WhatsAppWebhookEndpoints
{
    public static IEndpointRouteBuilder MapWhatsAppWebhook(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/whatsapp")
            .WithTags("WhatsApp")
            .AddEndpointFilter<ApiKeyEndpointFilter>();

        group.MapPost("/messages", ReceiveMessage)
            .WithName("ReceiveWhatsAppMessage")
            .WithSummary("Receive a user message from the WhatsApp bot")
            .WithDescription(
                "Validates and queues the message, then returns 202 immediately. The agent processes it in the " +
                "background and delivers the reply by calling the WhatsApp bot API (WhatsApp:BaseUrl + SendMessagePath).");

        return app;
    }

    internal static Results<Accepted<MessageAcceptedResponse>, Ok<MessageAcceptedResponse>, ProblemHttpResult> ReceiveMessage(
        IncomingWhatsAppMessageRequest request,
        IIncomingMessageQueue queue,
        IMessageDeduplicator deduplicator,
        TimeProvider time)
    {
        // At-least-once delivery from the bot: answer each message id only once.
        if (!deduplicator.TryRegister(request.MessageId))
            return TypedResults.Ok(new MessageAcceptedResponse(request.MessageId, "duplicate", queue.Count));

        var message = new IncomingMessage(
            request.MessageId,
            request.From.Trim(),
            request.Text,
            request.Timestamp ?? time.GetUtcNow(),
            request.SenderName);

        if (!queue.TryEnqueue(message))
            return TypedResults.Problem(
                title: "Agent is busy",
                detail: "The message queue is full. Retry later.",
                statusCode: StatusCodes.Status503ServiceUnavailable);

        return TypedResults.Accepted((string?)null, new MessageAcceptedResponse(request.MessageId, "queued", queue.Count));
    }
}
