using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FinanceAgent.Api.Contracts;
using FinanceAgent.Infrastructure.WhatsApp;

namespace FinanceAgent.Tests.Api;

public class ApiIntegrationTests(AgentApiFactory factory) : IClassFixture<AgentApiFactory>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private HttpClient Client(string? key = AgentApiFactory.ApiKey)
    {
        var client = factory.CreateClient();
        if (key is not null) client.DefaultRequestHeaders.Add("X-Api-Key", key);
        return client;
    }

    [Fact]
    public async Task Webhook_queues_the_message_and_the_worker_delivers_the_reply_to_whatsapp()
    {
        var client = Client();
        var id = $"wa-{Guid.NewGuid():N}";

        var response = await client.PostAsJsonAsync("/api/whatsapp/messages",
            new IncomingWhatsAppMessageRequest(id, "5511999990001", "Como começo a poupar?", SenderName: "Ana"));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var accepted = await response.Content.ReadFromJsonAsync<MessageAcceptedResponse>(Json);
        Assert.Equal("queued", accepted!.Status);

        // The reply is produced asynchronously by the background worker → poll the dev outbox.
        OutboxEntry? delivered = null;
        for (var i = 0; i < 50 && delivered is null; i++)
        {
            var outbox = await client.GetFromJsonAsync<List<OutboxEntry>>("/api/dev/outbox", Json);
            delivered = outbox!.FirstOrDefault(e => e.Message.ReplyToMessageId == id);
            if (delivered is null) await Task.Delay(100);
        }

        Assert.NotNull(delivered);
        Assert.Equal("5511999990001", delivered.Message.To);
        Assert.StartsWith("Comece anotando todos os gastos", delivered.Message.Text);
        Assert.Contains("Ainda não tenho acesso aos seus dados financeiros", delivered.Message.Text);
    }

    [Fact]
    public async Task Same_message_id_is_only_processed_once()
    {
        var client = Client();
        var body = new IncomingWhatsAppMessageRequest($"dup-{Guid.NewGuid():N}", "5511999990002", "Oi");

        var first = await client.PostAsJsonAsync("/api/whatsapp/messages", body);
        var second = await client.PostAsJsonAsync("/api/whatsapp/messages", body);

        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal("duplicate", (await second.Content.ReadFromJsonAsync<MessageAcceptedResponse>(Json))!.Status);
    }

    [Fact]
    public async Task Missing_or_wrong_api_key_is_rejected()
    {
        var body = new IncomingWhatsAppMessageRequest("k1", "5511999990003", "Oi");
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client(key: null).PostAsJsonAsync("/api/whatsapp/messages", body)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client(key: "wrong").PostAsJsonAsync("/api/whatsapp/messages", body)).StatusCode);
    }

    [Fact]
    public async Task Invalid_body_returns_validation_problem()
    {
        var response = await Client().PostAsJsonAsync("/api/whatsapp/messages", new { messageId = "x", from = "", text = "" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.True(problem.GetProperty("errors").EnumerateObject().Any());
    }

    [Fact]
    public async Task Chat_endpoint_answers_synchronously_and_reports_data_status()
    {
        var response = await Client().PostAsJsonAsync("/api/agent/chat", new AgentChatRequest("5511999990004", "Qual meu saldo?"));

        response.EnsureSuccessStatusCode();
        var chat = await response.Content.ReadFromJsonAsync<AgentChatResponse>(Json);
        Assert.Equal("NotConfigured", chat!.DataStatus);
        Assert.StartsWith("Comece anotando", chat.Reply);
        Assert.False(chat.IsFallback);
    }

    [Fact]
    public async Task Chat_endpoint_accepts_the_gateway_request_with_a_bearer_token()
    {
        // Exactly what the WhatsApp gateway (Baileys API) sends.
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", AgentApiFactory.ApiKey);

        var response = await client.PostAsJsonAsync("/api/agent/chat",
            new { userId = "5511999990005", message = "Como montar uma reserva?", senderName = "Ana", messageId = "3EB0C4A1F2" });

        response.EnsureSuccessStatusCode();
        var chat = await response.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.StartsWith("Comece anotando", chat.GetProperty("reply").GetString());
        Assert.False(chat.GetProperty("isOutOfScope").GetBoolean());
    }

    [Fact]
    public async Task Wrong_bearer_token_is_rejected()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "wrong");

        var response = await client.PostAsJsonAsync("/api/agent/chat", new AgentChatRequest("5511999990006", "Oi"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Conversation_can_be_reset()
    {
        var client = Client();
        await client.PostAsJsonAsync("/api/agent/chat", new AgentChatRequest("reset-user", "primeira"));

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/api/agent/conversations/reset-user")).StatusCode);

        factory.Llm.Calls.Clear();
        await client.PostAsJsonAsync("/api/agent/chat", new AgentChatRequest("reset-user", "segunda"));
        Assert.Equal(2, factory.Llm.Calls.Single().Count); // system + new message only: history was forgotten
    }

    [Fact]
    public async Task Health_endpoint_reports_the_model_state()
    {
        var response = await factory.CreateClient().GetAsync("/health");
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.True(body.GetProperty("checks").TryGetProperty("local-llm", out _));
    }
}
