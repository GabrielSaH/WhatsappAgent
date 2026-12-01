using FinanceAgent.Api.Contracts;
using FinanceAgent.Api.Security;
using FinanceAgent.Application.Agent;
using FinanceAgent.Domain.Messaging;
using Microsoft.AspNetCore.Http.HttpResults;

namespace FinanceAgent.Api.Endpoints;

/// <summary>
/// Synchronous access to the agent. The WhatsApp gateway (Baileys API) calls <c>POST /api/agent/chat</c> for every
/// user message and waits for the reply; tests, demos and other front-ends can use it too.
/// </summary>
public static partial class AgentEndpoints
{
    private const string LogCategory = "FinanceAgent.Api.Endpoints.AgentChat";

    public static IEndpointRouteBuilder MapAgentEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/agent")
            .WithTags("Agent")
            .AddEndpointFilter<ApiKeyEndpointFilter>();

        group.MapPost("/chat", Chat)
            .WithName("ChatWithAgent")
            .WithSummary("Ask the agent and wait for the reply (synchronous)")
            .WithDescription(
                "Used by the WhatsApp gateway for every user message. Same agent, memory and data as the queued " +
                "webhook flow, but the reply comes back in the HTTP response (typically 10–50 s with the local LLM).");

        group.MapDelete("/conversations/{userId}", ResetConversation)
            .WithName("ResetConversation")
            .WithSummary("Forget a user's conversation history");

        return app;
    }

    internal static async Task<Ok<AgentChatResponse>> Chat(
        AgentChatRequest request, ITreasurerAgent agent, TimeProvider time, ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var logger = loggers.CreateLogger(LogCategory);
        var messageId = string.IsNullOrWhiteSpace(request.MessageId) ? $"http-{Guid.NewGuid():N}" : request.MessageId.Trim();
        var message = new IncomingMessage(messageId, request.UserId.Trim(), request.Message, time.GetUtcNow(), request.SenderName);

        LogReceived(logger, message.MessageId, message.UserId, message.Text.Length);
        var reply = await agent.ReplyAsync(message, cancellationToken);
        LogReplied(logger, message.MessageId, reply.Elapsed.TotalSeconds, reply.InputTokens, reply.CachedInputTokens,
            reply.OutputTokens, reply.DataStatus.ToString(), reply.IsFallback, reply.IsOutOfScope);

        return TypedResults.Ok(new AgentChatResponse(
            reply.Text,
            reply.DataStatus.ToString(),
            Math.Round(reply.Elapsed.TotalSeconds, 2),
            reply.InputTokens,
            reply.CachedInputTokens,
            reply.OutputTokens,
            reply.IsFallback,
            reply.IsOutOfScope));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Chat request {MessageId} from {UserId} ({Length} chars)")]
    private static partial void LogReceived(ILogger logger, string messageId, string userId, int length);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Answered {MessageId} in {Seconds:F1}s (prompt {InputTokens} tok of which {CachedTokens} cached, reply {OutputTokens} tok, data {DataStatus}, fallback {IsFallback}, outOfScope {IsOutOfScope})")]
    private static partial void LogReplied(ILogger logger, string messageId, double seconds, long? inputTokens, long? cachedTokens,
        long? outputTokens, string dataStatus, bool isFallback, bool isOutOfScope);

    internal static async Task<NoContent> ResetConversation(string userId, ITreasurerAgent agent, CancellationToken cancellationToken)
    {
        await agent.ResetConversationAsync(userId, cancellationToken);
        return TypedResults.NoContent();
    }
}
