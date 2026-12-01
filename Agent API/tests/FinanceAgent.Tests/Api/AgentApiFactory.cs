using FinanceAgent.Tests.Fakes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FinanceAgent.Tests.Api;

/// <summary>Boots the real API in memory, with the LLM replaced by <see cref="FakeChatClient"/>.</summary>
public sealed class AgentApiFactory : WebApplicationFactory<Program>
{
    public const string ApiKey = "test-key";
    public FakeChatClient Llm { get; } = new() { Reply = "Comece anotando todos os gastos por 30 dias." };

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("WhatsApp:Mode", "DevOutbox");
        builder.UseSetting("FinancialData:Mode", "None");
        builder.UseSetting("Llm:WarmupOnStartup", "false");
        builder.UseSetting("ApiSecurity:InboundApiKey", ApiKey);

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IChatClient>();
            services.AddSingleton<IChatClient>(Llm);
        });
    }
}
