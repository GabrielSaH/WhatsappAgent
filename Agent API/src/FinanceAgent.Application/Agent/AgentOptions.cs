using System.ComponentModel.DataAnnotations;

namespace FinanceAgent.Application.Agent;

/// <summary>When to append the deterministic "I have no access to your data" notice to replies.</summary>
public enum NoDataNoticeMode
{
    /// <summary>Every reply produced without DB data gets the notice (strictest; default).</summary>
    EveryReply,

    /// <summary>Only the first reply of a conversation gets the notice.</summary>
    FirstReplyOnly,

    /// <summary>Never append it; rely only on the prompt instructions.</summary>
    Never,
}

/// <summary>Behaviour of the treasurer agent. Bound from the "Agent" configuration section.</summary>
public sealed class AgentOptions
{
    public const string SectionName = "Agent";

    /// <summary>Name the bot uses for itself.</summary>
    [Required]
    public string BotName { get; set; } = "Tesoureiro";

    /// <summary>Persona/rules prompt file, relative to the application folder.</summary>
    [Required]
    public string SystemPromptFile { get; set; } = "Prompts/system.pt-BR.md";

    /// <summary>Prompt block used when no financial data is available.</summary>
    [Required]
    public string NoDataPromptFile { get; set; } = "Prompts/no-data.pt-BR.md";

    /// <summary>Culture used to format money and dates in prompts.</summary>
    [Required]
    public string Culture { get; set; } = "pt-BR";

    /// <summary>IANA time zone used to tell the model what "today" is.</summary>
    [Required]
    public string TimeZone { get; set; } = "America/Sao_Paulo";

    /// <summary>
    /// How many previous messages (user + assistant) are sent to the model.
    /// Each one costs prompt-processing time on CPU, so keep this small.
    /// </summary>
    [Range(0, 40)]
    public int MaxHistoryMessages { get; set; } = 6;

    /// <summary>Upper bound on generated tokens per reply (~0.75 words per token in Portuguese).</summary>
    [Range(32, 2048)]
    public int MaxReplyTokens { get; set; } = 350;

    /// <summary>Sampling temperature. Low = more factual/consistent, which suits financial advice.</summary>
    [Range(0.0, 2.0)]
    public float Temperature { get; set; } = 0.4f;

    [Range(0.0, 1.0)]
    public float TopP { get; set; } = 0.9f;

    /// <summary>User messages longer than this are truncated before being sent to the model.</summary>
    [Range(100, 10000)]
    public int MaxIncomingCharacters { get; set; } = 1500;

    /// <summary>WhatsApp's hard limit is 4096 characters; keep a margin.</summary>
    [Range(200, 4000)]
    public int MaxReplyCharacters { get; set; } = 3000;

    public NoDataNoticeMode NoDataNotice { get; set; } = NoDataNoticeMode.EveryReply;

    /// <summary>Appended (by code, not by the model) when the reply was produced without DB data.</summary>
    [Required]
    public string NoDataNoticeText { get; set; } =
        "ℹ️ _Ainda não tenho acesso aos seus dados financeiros: as orientações acima são gerais._";

    /// <summary>Sent when the model fails (crash, timeout) so the user is never left without an answer.</summary>
    [Required]
    public string FallbackReplyText { get; set; } =
        "Desculpe, tive um problema técnico para responder agora. Pode tentar de novo em instantes? 🙏";

    /// <summary>
    /// Token the system prompt tells the model to answer with, and nothing else, when a message is not about
    /// finances (placeholder {{OUT_OF_SCOPE_MARKER}} in the prompt). When the model's output contains it, the agent
    /// sends <see cref="OutOfScopeReplyText"/> instead, so the refusal is fixed by code, not improvised by the model.
    /// </summary>
    [Required, MinLength(5)]
    public string OutOfScopeMarker { get; set; } = "[FORA_DO_ESCOPO]";

    /// <summary>Standard reply for messages outside the finance scope.</summary>
    [Required]
    public string OutOfScopeReplyText { get; set; } =
        "Desculpe, só posso ajudar com assuntos de *finanças*: orçamento, gastos, dívidas, investimentos, " +
        "metas e planejamento financeiro. 💰\n\nComo posso ajudar com o seu dinheiro hoje?";
}
