using FinanceAgent.Application.Abstractions;
using FinanceAgent.Infrastructure.Conversations;
using FinanceAgent.Infrastructure.FinancialData;
using FinanceAgent.Infrastructure.Http;
using FinanceAgent.Infrastructure.Llm;
using FinanceAgent.Infrastructure.Messaging;
using FinanceAgent.Infrastructure.Prompts;
using FinanceAgent.Infrastructure.WhatsApp;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;

namespace FinanceAgent.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Registers the concrete adapters behind the Application ports. Which implementation is used for
    /// WhatsApp and financial data is decided here, from configuration ("Mode" settings).
    /// </summary>
    public static IServiceCollection AddFinanceAgentInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(TimeProvider.System);

        services.AddLocalLlm();
        services.AddFinancialData(configuration);
        services.AddWhatsAppGateway(configuration);

        // Memory, queue, prompts.
        services.AddValidatedOptions<ConversationStoreOptions>(ConversationStoreOptions.SectionName);
        services.AddValidatedOptions<QueueOptions>(QueueOptions.SectionName);
        services.AddSingleton<IConversationStore, InMemoryConversationStore>();
        services.AddSingleton<IIncomingMessageQueue, ChannelIncomingMessageQueue>();
        services.AddSingleton<IMessageDeduplicator, InMemoryMessageDeduplicator>();
        services.AddSingleton<IPromptTemplateSource, FilePromptTemplateSource>();
        return services;
    }

    /// <summary>
    /// The local model, exposed as Microsoft.Extensions.AI's <see cref="IChatClient"/> and wrapped in the standard
    /// middleware pipeline (here: logging). OpenTelemetry, caching, rate limiting, function calling, etc. are
    /// added the same way — one line each — without touching the adapter.
    /// </summary>
    public static IServiceCollection AddLocalLlm(this IServiceCollection services)
    {
        services.AddValidatedOptions<LlamaSharpOptions>(LlamaSharpOptions.SectionName);
        services.AddSingleton<LlamaModelHost>();
        services.AddSingleton<LlamaSharpChatClient>();
        services.AddChatClient(sp => sp.GetRequiredService<LlamaSharpChatClient>())
            .UseLogging();
        services.AddHostedService<ModelWarmupService>();
        return services;
    }

    private static void AddFinancialData(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddValidatedOptions<FinancialDataOptions>(FinancialDataOptions.SectionName);
        var options = configuration.GetSection(FinancialDataOptions.SectionName).Get<FinancialDataOptions>() ?? new();

        switch (options.Mode)
        {
            case FinancialDataMode.Sample:
                services.AddSingleton<IFinancialDataProvider, SampleFinancialDataProvider>();
                break;

            case FinancialDataMode.Http:
                if (string.IsNullOrWhiteSpace(options.BaseUrl))
                    throw new OptionsValidationException(FinancialDataOptions.SectionName, typeof(FinancialDataOptions),
                        ["FinancialData:BaseUrl is required when FinancialData:Mode is Http."]);

                services.AddHttpClient<HttpFinancialDataProvider>(http =>
                    {
                        http.BaseAddress = new Uri(options.BaseUrl);
                        ApiKeyAuthentication.Apply(http, options.ApiKeyHeader, options.ApiKey);
                    })
                    .AddStandardResilienceHandler(r =>
                    {
                        // Fail fast: an answer without data now beats a perfect answer much later.
                        r.AttemptTimeout.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
                        r.Retry.MaxRetryAttempts = 1;
                        r.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds * 2 + 1);
                        r.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(Math.Max(30, options.TimeoutSeconds * 2));
                    });

                services.AddSingleton<IFinancialDataProvider>(sp =>
                {
                    IFinancialDataProvider http = sp.GetRequiredService<HttpFinancialDataProvider>();
                    return options.CacheSeconds > 0
                        ? new CachingFinancialDataProvider(http, sp.GetRequiredService<IOptions<FinancialDataOptions>>(),
                            sp.GetRequiredService<TimeProvider>())
                        : http;
                });
                break;

            default:
                services.AddSingleton<IFinancialDataProvider, NotConfiguredFinancialDataProvider>();
                break;
        }
    }

    private static void AddWhatsAppGateway(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddValidatedOptions<WhatsAppOptions>(WhatsAppOptions.SectionName);
        var options = configuration.GetSection(WhatsAppOptions.SectionName).Get<WhatsAppOptions>() ?? new();

        if (options.Mode == WhatsAppGatewayMode.DevOutbox)
        {
            services.AddSingleton<DevOutboxWhatsAppGateway>();
            services.AddSingleton<IWhatsAppGateway>(sp => sp.GetRequiredService<DevOutboxWhatsAppGateway>());
            return;
        }

        services.AddHttpClient<IWhatsAppGateway, HttpWhatsAppGateway>(http =>
            {
                http.BaseAddress = new Uri(options.BaseUrl);
                ApiKeyAuthentication.Apply(http, options.ApiKeyHeader, options.ApiKey);
            })
            .AddStandardResilienceHandler(r =>
            {
                r.AttemptTimeout.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
                r.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds * 4);
                r.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(Math.Max(30, options.TimeoutSeconds * 2));
                r.Retry.MaxRetryAttempts = 3;
            });
    }

    private static void AddValidatedOptions<T>(this IServiceCollection services, string section) where T : class =>
        services.AddOptions<T>().BindConfiguration(section).ValidateDataAnnotations().ValidateOnStart();
}
