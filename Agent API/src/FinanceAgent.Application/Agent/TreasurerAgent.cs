using FinanceAgent.Application.Abstractions;
using FinanceAgent.Application.Agent.PostProcessing;
using FinanceAgent.Application.Agent.Prompting;
using FinanceAgent.Domain.Agent;
using FinanceAgent.Domain.Conversations;
using FinanceAgent.Domain.Finance;
using FinanceAgent.Domain.Messaging;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FinanceAgent.Application.Agent;

/// <summary>
/// The "private treasurer" agent. Orchestrates one request/response cycle:
/// <list type="number">
///   <item>load short-term memory (conversation history) and the user's financial data — in parallel;</item>
///   <item>build the prompt (persona + data or "no data" instructions + history + new message);</item>
///   <item>call the LLM through the standard <see cref="IChatClient"/> abstraction;</item>
///   <item>post-process the text for WhatsApp (or swap an out-of-scope answer for the standard refusal);</item>
///   <item>save the exchange to memory;</item>
///   <item>append the deterministic "no DB access" notice when applicable.</item>
/// </list>
/// The agent never knows which LLM, database or messaging platform is behind its ports.
/// </summary>
public sealed partial class TreasurerAgent(
    IChatClient chatClient,
    IPromptBuilder promptBuilder,
    IFinancialDataProvider financialData,
    IConversationStore conversations,
    ReplyPostProcessor postProcessor,
    IOptions<AgentOptions> options,
    TimeProvider timeProvider,
    ILogger<TreasurerAgent> logger) : ITreasurerAgent
{
    private readonly AgentOptions _options = options.Value;

    public async Task<AgentReply> ReplyAsync(IncomingMessage message, CancellationToken cancellationToken)
    {
        var started = timeProvider.GetTimestamp();
        var userText = Truncate(message.Text.Trim(), _options.MaxIncomingCharacters);

        // 1. Memory + financial data, fetched concurrently (independent I/O).
        var historyTask = conversations.GetRecentAsync(message.UserId, _options.MaxHistoryMessages, cancellationToken);
        var dataTask = financialData.GetSnapshotAsync(message.UserId, cancellationToken);
        await Task.WhenAll(historyTask, dataTask);
        var history = historyTask.Result;
        var data = dataTask.Result;
        LogDataStatus(message.UserId, data.Status, data.Detail);

        // 2. Prompt.
        var prompt = promptBuilder.Build(new PromptInput(userText, history, data, message.SenderName));
        var chatOptions = new ChatOptions
        {
            MaxOutputTokens = _options.MaxReplyTokens,
            Temperature = _options.Temperature,
            TopP = _options.TopP,
        };

        // 3. LLM.
        ChatResponse response;
        try
        {
            response = await chatClient.GetResponseAsync(prompt, chatOptions, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogLlmFailure(ex, message.UserId);
            return Fallback(data.Status, started);
        }

        // 4. Post-processing. Off-topic messages: the prompt makes the model answer with the out-of-scope marker
        //    only, and code swaps it for the fixed refusal text (even if the model wrote more around it).
        var modelText = postProcessor.Clean(response.Text);
        var outOfScope = IsOutOfScope(modelText);
        var reply = outOfScope
            ? _options.OutOfScopeReplyText
            : postProcessor.Process(response.Text, _options.MaxReplyCharacters);
        if (reply.Length == 0)
        {
            LogEmptyReply(message.UserId);
            return Fallback(data.Status, started);
        }
        if (outOfScope) LogOutOfScope(message.UserId);

        // 5. Memory. Stores the model's own (cleaned) wording, not the WhatsApp-formatted text, so the next
        //    prompt starts with exactly the tokens already in the KV cache. The no-data notice is NOT stored:
        //    the model should not learn to repeat it, and it would waste tokens in every later prompt.
        var now = timeProvider.GetUtcNow();
        await conversations.AppendAsync(message.UserId,
            [new ConversationTurn(ConversationRole.User, userText, message.ReceivedAt),
             new ConversationTurn(ConversationRole.Assistant, modelText, now)],
            cancellationToken);

        // 6. Transparency guarantee, enforced by code rather than trusted to the model. Not added to a refusal.
        if (!outOfScope && ShouldAppendNoDataNotice(data, isFirstReply: history.Count == 0))
            reply = $"{reply}\n\n{_options.NoDataNoticeText}";

        return new AgentReply(
            reply,
            data.Status,
            timeProvider.GetElapsedTime(started),
            response.Usage?.InputTokenCount,
            response.Usage?.OutputTokenCount,
            CachedInputTokens: response.Usage?.CachedInputTokenCount,
            IsOutOfScope: outOfScope);
    }

    /// <summary>
    /// True when the model flagged the message as not about finances. Matches the marker's inner word
    /// ("FORA_DO_ESCOPO"), so a missing bracket or different casing still counts.
    /// </summary>
    internal bool IsOutOfScope(string modelText)
    {
        var token = _options.OutOfScopeMarker.Trim().Trim('[', ']').Trim();
        return token.Length > 0 && modelText.Contains(token, StringComparison.OrdinalIgnoreCase);
    }

    public Task ResetConversationAsync(string userId, CancellationToken cancellationToken) =>
        conversations.ClearAsync(userId, cancellationToken);

    internal bool ShouldAppendNoDataNotice(FinancialDataResult data, bool isFirstReply) =>
        !data.HasData && _options.NoDataNotice switch
        {
            NoDataNoticeMode.EveryReply => true,
            NoDataNoticeMode.FirstReplyOnly => isFirstReply,
            _ => false,
        };

    private AgentReply Fallback(FinancialDataStatus status, long started) =>
        new(_options.FallbackReplyText, status, timeProvider.GetElapsedTime(started), IsFallback: true);

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max] + " […]";

    [LoggerMessage(Level = LogLevel.Debug, Message = "Financial data for {UserId}: {Status} ({Detail})")]
    private partial void LogDataStatus(string userId, FinancialDataStatus status, string? detail);

    [LoggerMessage(Level = LogLevel.Error, Message = "LLM call failed for {UserId}; sending fallback reply")]
    private partial void LogLlmFailure(Exception ex, string userId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "LLM returned an empty reply for {UserId}; sending fallback reply")]
    private partial void LogEmptyReply(string userId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Message from {UserId} is outside the finance scope; sending the standard refusal")]
    private partial void LogOutOfScope(string userId);
}
