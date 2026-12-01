using System.ComponentModel.DataAnnotations;

namespace FinanceAgent.Api.Contracts;

/// <summary>
/// Synchronous call: ask the agent and get the reply in the HTTP response. This is what the WhatsApp gateway
/// (Baileys API) calls for every user message, waiting for the answer:
/// <code>
/// { "userId": "5547999999999", "message": "Quanto devo guardar por mês?", "senderName": "Ana", "messageId": "3EB0C4A1F2" }
/// </code>
/// </summary>
/// <param name="UserId">The user's phone number (digits with country code). Also the key for conversation memory and
/// the financial DB lookup.</param>
/// <param name="Message">The user's text.</param>
/// <param name="SenderName">WhatsApp display name, if known.</param>
/// <param name="MessageId">WhatsApp message id, for log correlation. Generated when omitted.</param>
public sealed record AgentChatRequest(
    [property: Required, StringLength(100, MinimumLength = 1)] string UserId,
    [property: Required, StringLength(4096, MinimumLength = 1)] string Message,
    [property: StringLength(100)] string? SenderName = null,
    [property: StringLength(200)] string? MessageId = null);

public sealed record AgentChatResponse(
    string Reply,
    string DataStatus,
    double ElapsedSeconds,
    long? PromptTokens,
    long? CachedPromptTokens,
    long? ReplyTokens,
    bool IsFallback,
    bool IsOutOfScope = false);
