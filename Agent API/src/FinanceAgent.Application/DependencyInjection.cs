using FinanceAgent.Application.Agent;
using FinanceAgent.Application.Agent.PostProcessing;
using FinanceAgent.Application.Agent.Prompting;
using FinanceAgent.Application.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FinanceAgent.Application;

public static class DependencyInjection
{
    /// <summary>
    /// Registers the agent logic. The ports it needs (IChatClient, IFinancialDataProvider, IConversationStore,
    /// IWhatsAppGateway, IPromptTemplateSource) are provided by the Infrastructure layer.
    /// </summary>
    public static IServiceCollection AddFinanceAgentApplication(this IServiceCollection services)
    {
        services.AddOptions<AgentOptions>()
            .BindConfiguration(AgentOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<FinancialContextFormatter>();
        services.AddSingleton<IPromptBuilder, PromptBuilder>();
        services.AddSingleton<ReplyPostProcessor>();
        services.AddSingleton<ITreasurerAgent, TreasurerAgent>();
        services.AddSingleton<IMessageProcessor, MessageProcessor>();
        return services;
    }
}
