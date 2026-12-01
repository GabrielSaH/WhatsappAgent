using System.Text.Json.Serialization;

namespace FinanceAgent.Infrastructure.WhatsApp;

/// <summary>
/// JSON body POSTed to the WhatsApp gateway (Baileys API, <c>POST /api/messages/send</c>) to deliver a reply:
/// <code>{ "phone": "5511999998888", "message": "texto", "replyToMessageId": "ABC123" }</code>
/// The gateway requires <c>phone</c> and <c>message</c>; <c>replyToMessageId</c> is informational (ignored today).
/// This record is the only place that knows the gateway's body shape.
/// </summary>
public sealed record SendMessageRequest(
    [property: JsonPropertyName("phone")] string Phone,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("replyToMessageId")] string? ReplyToMessageId);
