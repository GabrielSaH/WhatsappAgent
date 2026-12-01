using FinanceAgent.Domain.Agent;
using FinanceAgent.Domain.Messaging;

namespace FinanceAgent.Application.Agent;

/// <summary>The finance agent: turns one user message into one reply.</summary>
public interface ITreasurerAgent
{
    Task<AgentReply> ReplyAsync(IncomingMessage message, CancellationToken cancellationToken);

    /// <summary>Forgets the conversation history of a user ("start over").</summary>
    Task ResetConversationAsync(string userId, CancellationToken cancellationToken);
}
