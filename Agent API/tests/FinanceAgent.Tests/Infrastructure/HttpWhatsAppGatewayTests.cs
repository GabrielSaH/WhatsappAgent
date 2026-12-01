using System.Net;
using System.Text.Json;
using FinanceAgent.Domain.Messaging;
using FinanceAgent.Infrastructure.Http;
using FinanceAgent.Infrastructure.WhatsApp;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace FinanceAgent.Tests.Infrastructure;

/// <summary>The outbound reply must match the WhatsApp gateway's POST /api/messages/send contract.</summary>
public class HttpWhatsAppGatewayTests
{
    private sealed class RecordingHandler : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private static async Task<RecordingHandler> Send(OutgoingMessage message, string header = "Authorization", string? key = "bot-key-0123456789")
    {
        var options = new WhatsAppOptions { ApiKeyHeader = header, ApiKey = key };
        var handler = new RecordingHandler();
        var http = new HttpClient(handler) { BaseAddress = new Uri("http://gateway.local") };
        ApiKeyAuthentication.Apply(http, options.ApiKeyHeader, options.ApiKey);

        await new HttpWhatsAppGateway(http, Options.Create(options), NullLogger<HttpWhatsAppGateway>.Instance)
            .SendAsync(message, default);
        return handler;
    }

    [Fact]
    public async Task Posts_phone_and_message_with_a_bearer_token()
    {
        var sent = await Send(new OutgoingMessage("5511999998888", "Olá!", "wamid-1"));

        Assert.Equal(HttpMethod.Post, sent.Request!.Method);
        Assert.Equal("/api/messages/send", sent.Request.RequestUri!.AbsolutePath);
        Assert.Equal("Bearer", sent.Request.Headers.Authorization!.Scheme);
        Assert.Equal("bot-key-0123456789", sent.Request.Headers.Authorization.Parameter);

        var body = JsonDocument.Parse(sent.Body!).RootElement;
        Assert.Equal("5511999998888", body.GetProperty("phone").GetString());
        Assert.Equal("Olá!", body.GetProperty("message").GetString());
    }

    [Fact]
    public async Task A_phone_jid_is_sent_as_plain_digits()
    {
        var sent = await Send(new OutgoingMessage("5511999998888:4@s.whatsapp.net", "Oi"));
        Assert.Equal("5511999998888", JsonDocument.Parse(sent.Body!).RootElement.GetProperty("phone").GetString());
    }

    [Fact]
    public async Task A_custom_header_carries_the_raw_key()
    {
        var sent = await Send(new OutgoingMessage("5511999998888", "Oi"), header: "X-Api-Key", key: "k");

        Assert.Null(sent.Request!.Headers.Authorization);
        Assert.Equal("k", sent.Request.Headers.GetValues("X-Api-Key").Single());
    }
}
