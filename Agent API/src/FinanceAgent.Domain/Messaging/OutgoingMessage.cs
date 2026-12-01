namespace FinanceAgent.Domain.Messaging;

/// <summary>A reply the agent wants delivered to a user through the WhatsApp bot API.</summary>
/// <param name="To">Destination user id (same value as <see cref="IncomingMessage.UserId"/>).</param>
/// <param name="Text">Reply body, already formatted for WhatsApp.</param>
/// <param name="ReplyToMessageId">Original message id, so the bot can quote it if it supports that.</param>
public sealed record OutgoingMessage(string To, string Text, string? ReplyToMessageId = null);
