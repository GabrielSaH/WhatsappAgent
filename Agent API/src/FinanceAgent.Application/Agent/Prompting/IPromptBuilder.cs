using FinanceAgent.Domain.Conversations;
using FinanceAgent.Domain.Finance;
using Microsoft.Extensions.AI;

namespace FinanceAgent.Application.Agent.Prompting;

/// <summary>Everything the prompt builder needs to assemble one model call.</summary>
public sealed record PromptInput(
    string UserMessage,
    IReadOnlyList<ConversationTurn> History,
    FinancialDataResult FinancialData,
    string? UserDisplayName);

/// <summary>Assembles the list of chat messages sent to the LLM.</summary>
public interface IPromptBuilder
{
    IReadOnlyList<ChatMessage> Build(PromptInput input);
}
