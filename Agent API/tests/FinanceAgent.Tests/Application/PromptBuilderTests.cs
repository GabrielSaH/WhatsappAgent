using FinanceAgent.Application.Agent.Prompting;
using FinanceAgent.Domain.Conversations;
using FinanceAgent.Domain.Finance;
using FinanceAgent.Tests.Fakes;
using Microsoft.Extensions.AI;

namespace FinanceAgent.Tests.Application;

public class PromptBuilderTests
{
    private static PromptBuilder Create() =>
        new(new StaticPromptSource(), new FinancialContextFormatter(), TestData.AgentOptions(), new FixedTimeProvider(TestData.Now));

    [Fact]
    public void Without_data_the_system_prompt_says_there_is_no_access()
    {
        var messages = Create().Build(new PromptInput("Qual meu saldo?", [], FinancialDataResult.NotConfigured(), null));

        Assert.Equal(2, messages.Count);
        Assert.Equal(ChatRole.System, messages[0].Role);
        Assert.Contains("STATUS: SEM ACESSO", messages[0].Text);
        Assert.Contains("Você é Tesoureiro. Hoje é terça-feira, 24/11/2026.", messages[0].Text); // 12:00 in São Paulo
        Assert.Equal(ChatRole.User, messages[1].Role);
        Assert.Equal("Qual meu saldo?", messages[1].Text);
    }

    [Fact]
    public void With_data_the_system_prompt_contains_the_snapshot()
    {
        var messages = Create().Build(new PromptInput("Oi", [], FinancialDataResult.Available(TestData.Snapshot()), "Ana"));

        Assert.Contains("STATUS: DISPONÍVEL", messages[0].Text);
        Assert.DoesNotContain("SEM ACESSO", messages[0].Text);
        Assert.Contains("\"Ana\"", messages[0].Text);
    }

    [Fact]
    public void Out_of_scope_marker_placeholder_is_filled()
    {
        var source = new InlinePromptSource("Fora do escopo? Responda {{OUT_OF_SCOPE_MARKER}}.");
        var builder = new PromptBuilder(source, new FinancialContextFormatter(), TestData.AgentOptions(), new FixedTimeProvider(TestData.Now));

        var system = builder.Build(new PromptInput("Oi", [], FinancialDataResult.NotConfigured(), null))[0].Text;

        Assert.Contains("Responda [FORA_DO_ESCOPO].", system);
    }

    [Fact]
    public void Shipped_system_prompt_restricts_the_agent_to_finances()
    {
        // The code only recognises a refusal through this marker: the prompt must keep asking for it.
        var prompt = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Prompts", "system.pt-BR.md"));

        Assert.Contains("{{OUT_OF_SCOPE_MARKER}}", prompt);
        Assert.Contains("SOMENTE finanças", prompt);
    }

    private sealed class InlinePromptSource(string system) : FinanceAgent.Application.Abstractions.IPromptTemplateSource
    {
        public FinanceAgent.Application.Abstractions.PromptTemplates Get() => new(system, "SEM ACESSO");
    }

    [Fact]
    public void User_name_comes_after_the_shared_prefix_so_the_kv_cache_can_be_reused()
    {
        var a = Create().Build(new PromptInput("Oi", [], FinancialDataResult.NotConfigured(), "Ana"))[0].Text!;
        var b = Create().Build(new PromptInput("Oi", [], FinancialDataResult.NotConfigured(), "Bruno"))[0].Text!;

        var common = a.Zip(b).TakeWhile(p => p.First == p.Second).Count();
        Assert.True(common > a.IndexOf("SEM ACESSO", StringComparison.Ordinal),
            "Persona + no-data block must be identical for every user (cacheable prefix).");
    }

    [Fact]
    public void History_is_placed_between_system_and_new_message_in_order()
    {
        ConversationTurn[] history =
        [
            new(ConversationRole.User, "pergunta 1", TestData.Now),
            new(ConversationRole.Assistant, "resposta 1", TestData.Now),
        ];

        var messages = Create().Build(new PromptInput("pergunta 2", history, FinancialDataResult.NotConfigured(), null));

        Assert.Equal([ChatRole.System, ChatRole.User, ChatRole.Assistant, ChatRole.User], messages.Select(m => m.Role));
        Assert.Equal(["pergunta 1", "resposta 1", "pergunta 2"], messages.Skip(1).Select(m => m.Text));
    }
}
