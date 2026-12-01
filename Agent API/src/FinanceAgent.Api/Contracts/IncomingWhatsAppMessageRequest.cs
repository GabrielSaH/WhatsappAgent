using System.ComponentModel.DataAnnotations;

namespace FinanceAgent.Api.Contracts;

/// <summary>
/// Body the WhatsApp bot POSTs to /api/whatsapp/messages for every text message a user sends.
/// <code>
/// { "messageId": "3EB0C4A1F2", "from": "5511999998888", "text": "Quanto devo guardar por mês?",
///   "timestamp": "2026-11-24T14:03:00-03:00", "senderName": "Ana" }
/// </code>
/// </summary>
public sealed record IncomingWhatsAppMessageRequest(
    [property: Required, StringLength(200, MinimumLength = 1)] string MessageId,
    [property: Required, StringLength(100, MinimumLength = 3)] string From,
    [property: Required, StringLength(4096, MinimumLength = 1)] string Text,
    DateTimeOffset? Timestamp = null,
    [property: StringLength(100)] string? SenderName = null);

/// <summary>Immediate answer to the webhook: the reply itself is delivered later through the bot API.</summary>
/// <param name="Status">"queued" or "duplicate".</param>
/// <param name="QueueLength">Messages waiting ahead (rough indicator of delay).</param>
public sealed record MessageAcceptedResponse(string MessageId, string Status, int QueueLength);
