using System.Globalization;
using System.Text;
using FinanceAgent.Application.Abstractions;
using FinanceAgent.Domain.Conversations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace FinanceAgent.Application.Agent.Prompting;

/// <summary>
/// Builds the message list for one model call:
/// <code>
/// [system]    persona + rules            (static, from Prompts/system.*.md)
///             + "DADOS FINANCEIROS" block (user's data  OR  "no access" instructions)
/// [user]      ┐
/// [assistant] │ last N messages of the conversation (short-term memory)
/// [user]      ┘
/// [user]      the new message
/// </code>
/// The static persona comes first on purpose: identical prefixes across calls are what an LLM
/// server can cache (KV-cache reuse), which is the main future optimisation for CPU inference.
/// </summary>
public sealed class PromptBuilder(
    IPromptTemplateSource templates,
    FinancialContextFormatter formatter,
    IOptions<AgentOptions> options,
    TimeProvider timeProvider) : IPromptBuilder
{
    private readonly AgentOptions _options = options.Value;
    private readonly CultureInfo _culture = CultureInfo.GetCultureInfo(options.Value.Culture);

    public IReadOnlyList<ChatMessage> Build(PromptInput input)
    {
        var messages = new List<ChatMessage>(input.History.Count + 2)
        {
            new(ChatRole.System, BuildSystemPrompt(input)),
        };

        foreach (var turn in input.History)
        {
            var role = turn.Role == ConversationRole.User ? ChatRole.User : ChatRole.Assistant;
            messages.Add(new ChatMessage(role, turn.Content));
        }

        messages.Add(new ChatMessage(ChatRole.User, input.UserMessage));
        return messages;
    }

    private string BuildSystemPrompt(PromptInput input)
    {
        var t = templates.Get();
        var sb = new StringBuilder();

        // Order matters for the KV cache: most-shared text first, most user-specific text last.
        // 1) persona/rules — identical for everyone
        sb.AppendLine(Fill(t.System).Trim());

        // 2) data block — identical for everyone while there is no DB ("no access" text), per user afterwards
        sb.AppendLine();
        sb.AppendLine(input.FinancialData.HasData
            ? formatter.Format(input.FinancialData.Snapshot!, _culture)
            : Fill(t.NoData).Trim());

        // 3) per-user details
        if (!string.IsNullOrWhiteSpace(input.UserDisplayName))
            sb.AppendLine().AppendLine($"O nome do usuário no WhatsApp é \"{input.UserDisplayName.Trim()}\".");

        return sb.ToString().TrimEnd();
    }

    private string Fill(string template) => template
        .Replace("{{BOT_NAME}}", _options.BotName, StringComparison.Ordinal)
        .Replace("{{OUT_OF_SCOPE_MARKER}}", _options.OutOfScopeMarker, StringComparison.Ordinal)
        .Replace("{{TODAY}}", Today(), StringComparison.Ordinal);

    private string Today()
    {
        var now = timeProvider.GetUtcNow();
        try
        {
            now = TimeZoneInfo.ConvertTime(now, TimeZoneInfo.FindSystemTimeZoneById(_options.TimeZone));
        }
        catch (TimeZoneNotFoundException) { /* keep UTC */ }

        // e.g. "terça-feira, 24/11/2026"
        return now.ToString("dddd, dd/MM/yyyy", _culture);
    }
}
