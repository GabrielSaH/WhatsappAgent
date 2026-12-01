namespace FinanceAgent.Domain.Messaging;

/// <summary>
/// A text message a user sent to the bot on WhatsApp, after it has been received by our API.
/// </summary>
/// <param name="MessageId">Id assigned by the WhatsApp bot. Used to discard duplicate deliveries.</param>
/// <param name="UserId">
/// Who sent it (phone number / WhatsApp JID, e.g. "5511999998888"). The agent treats it as an opaque key:
/// it is used to look up conversation history, to query the financial DB API and to address the reply.
/// </param>
/// <param name="Text">The message body.</param>
/// <param name="ReceivedAt">When the message was sent / received.</param>
/// <param name="SenderName">Optional display name ("pushname") of the sender.</param>
public sealed record IncomingMessage(
    string MessageId,
    string UserId,
    string Text,
    DateTimeOffset ReceivedAt,
    string? SenderName = null);
