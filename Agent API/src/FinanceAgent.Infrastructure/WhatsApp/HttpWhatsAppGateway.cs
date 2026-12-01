using System.Net.Http.Json;
using FinanceAgent.Application.Abstractions;
using FinanceAgent.Domain.Messaging;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FinanceAgent.Infrastructure.WhatsApp;

/// <summary>
/// Delivers replies by calling the WhatsApp gateway (Baileys API) over HTTP: POST /api/messages/send.
/// The <see cref="HttpClient"/> comes from IHttpClientFactory with base address, auth header, timeout and a
/// standard resilience pipeline (retry with back-off + circuit breaker) configured in DependencyInjection.
/// </summary>
internal sealed partial class HttpWhatsAppGateway(
    HttpClient http,
    IOptions<WhatsAppOptions> options,
    ILogger<HttpWhatsAppGateway> logger) : IWhatsAppGateway
{
    public async Task SendAsync(OutgoingMessage message, CancellationToken cancellationToken)
    {
        // The gateway addresses users by phone number; send plain digits when the user id is a phone/JID.
        var phone = PhoneNumber.TryNormalize(message.To) ?? message.To;
        var body = new SendMessageRequest(phone, message.Text, message.ReplyToMessageId);
        using var response = await http.PostAsJsonAsync(options.Value.SendMessagePath, body, cancellationToken);
        response.EnsureSuccessStatusCode();
        LogSent(message.To, message.Text.Length, (int)response.StatusCode);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Reply delivered to {To} ({Length} chars), bot API answered {Status}")]
    private partial void LogSent(string to, int length, int status);
}
