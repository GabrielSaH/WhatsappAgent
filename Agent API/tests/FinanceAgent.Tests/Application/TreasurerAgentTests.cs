using FinanceAgent.Application.Agent;
using FinanceAgent.Application.Agent.PostProcessing;
using FinanceAgent.Application.Agent.Prompting;
using FinanceAgent.Domain.Conversations;
using FinanceAgent.Domain.Finance;
using FinanceAgent.Domain.Messaging;
using FinanceAgent.Infrastructure.Conversations;
using FinanceAgent.Tests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace FinanceAgent.Tests.Application;

public class TreasurerAgentTests
{
    private readonly FakeChatClient _llm = new() { Reply = "**Dica**: guarde 10% da renda." };
    private readonly FixedTimeProvider _time = new(TestData.Now);
    private readonly InMemoryConversationStore _memory;

    public TreasurerAgentTests() =>
        _memory = new InMemoryConversationStore(Options.Create(new ConversationStoreOptions()), _time);

    private TreasurerAgent Create(FinancialDataResult data, Action<AgentOptions>? configure = null)
    {
        var options = TestData.AgentOptions(configure);
        var prompts = new PromptBuilder(new StaticPromptSource(), new FinancialContextFormatter(), options, _time);
        return new TreasurerAgent(_llm, prompts, new FixedDataProvider(data), _memory, new ReplyPostProcessor(),
            options, _time, NullLogger<TreasurerAgent>.Instance);
    }

    private static IncomingMessage Msg(string text = "Como economizar?") => new("m1", "u1", text, TestData.Now, "Ana");

    [Fact]
    public async Task Without_data_the_reply_carries_the_no_access_notice()
    {
        var reply = await Create(FinancialDataResult.NotConfigured()).ReplyAsync(Msg(), default);

        Assert.StartsWith("*Dica*: guarde 10% da renda.", reply.Text); // formatted for WhatsApp
        Assert.EndsWith(new AgentOptions().NoDataNoticeText, reply.Text);
        Assert.Equal(FinancialDataStatus.NotConfigured, reply.DataStatus);
        Assert.False(reply.IsFallback);
    }

    [Fact]
    public async Task With_data_there_is_no_notice()
    {
        var reply = await Create(FinancialDataResult.Available(TestData.Snapshot())).ReplyAsync(Msg(), default);

        Assert.DoesNotContain(new AgentOptions().NoDataNoticeText, reply.Text);
        Assert.Equal(FinancialDataStatus.Available, reply.DataStatus);
        Assert.Contains("STATUS: DISPONÍVEL", _llm.Calls.Single()[0].Text);
    }

    [Fact]
    public async Task FirstReplyOnly_mode_shows_notice_once_per_conversation()
    {
        var agent = Create(FinancialDataResult.Unreachable("timeout"), o => o.NoDataNotice = NoDataNoticeMode.FirstReplyOnly);
        var notice = new AgentOptions().NoDataNoticeText;

        Assert.Contains(notice, (await agent.ReplyAsync(Msg(), default)).Text);
        Assert.DoesNotContain(notice, (await agent.ReplyAsync(Msg("E agora?"), default)).Text);
    }

    [Fact]
    public async Task Memory_keeps_the_model_wording_without_the_notice()
    {
        await Create(FinancialDataResult.NotConfigured()).ReplyAsync(Msg(), default);

        var history = await _memory.GetRecentAsync("u1", 10, default);
        Assert.Equal(2, history.Count);
        Assert.Equal(new ConversationTurn(ConversationRole.User, "Como economizar?", TestData.Now), history[0]);
        Assert.Equal("**Dica**: guarde 10% da renda.", history[1].Content); // raw (cache-friendly), no notice
    }

    [Fact]
    public async Task History_is_sent_to_the_model_on_the_next_message()
    {
        var agent = Create(FinancialDataResult.NotConfigured());
        await agent.ReplyAsync(Msg("primeira"), default);
        await agent.ReplyAsync(Msg("segunda"), default);

        var second = _llm.Calls[1];
        Assert.Equal(["primeira", "**Dica**: guarde 10% da renda.", "segunda"], second.Skip(1).Select(m => m.Text));
    }

    [Fact]
    public async Task LLM_failure_returns_the_fallback_and_does_not_touch_memory()
    {
        _llm.Throw = new InvalidOperationException("model crashed");

        var reply = await Create(FinancialDataResult.NotConfigured()).ReplyAsync(Msg(), default);

        Assert.True(reply.IsFallback);
        Assert.Equal(new AgentOptions().FallbackReplyText, reply.Text);
        Assert.Empty(await _memory.GetRecentAsync("u1", 10, default));
    }

    [Fact]
    public async Task Empty_model_output_returns_the_fallback()
    {
        _llm.Reply = "<think>hmm</think>   ";
        var reply = await Create(FinancialDataResult.NotConfigured()).ReplyAsync(Msg(), default);
        Assert.True(reply.IsFallback);
    }

    [Fact]
    public async Task Passes_generation_settings_to_the_model()
    {
        await Create(FinancialDataResult.NotConfigured(), o => { o.MaxReplyTokens = 123; o.Temperature = 0.2f; })
            .ReplyAsync(Msg(), default);

        Assert.Equal(123, _llm.LastOptions!.MaxOutputTokens);
        Assert.Equal(0.2f, _llm.LastOptions.Temperature);
    }

    [Theory]
    [InlineData("[FORA_DO_ESCOPO]")]
    [InlineData("FORA_DO_ESCOPO")]                                   // brackets dropped by the model
    [InlineData("Aqui vai uma receita de bolo... [fora_do_escopo]")] // marker plus text it should not have written
    public async Task Out_of_scope_marker_is_replaced_by_the_standard_refusal(string modelOutput)
    {
        _llm.Reply = modelOutput;

        var reply = await Create(FinancialDataResult.NotConfigured()).ReplyAsync(Msg("Me passa uma receita de bolo?"), default);

        Assert.True(reply.IsOutOfScope);
        Assert.False(reply.IsFallback);
        Assert.Equal(new AgentOptions().OutOfScopeReplyText, reply.Text); // no "no data" notice on a refusal
    }

    [Fact]
    public async Task Out_of_scope_exchange_is_kept_in_memory_as_the_model_wrote_it()
    {
        _llm.Reply = "[FORA_DO_ESCOPO]";

        await Create(FinancialDataResult.NotConfigured()).ReplyAsync(Msg("Quem ganhou o jogo ontem?"), default);

        var history = await _memory.GetRecentAsync("u1", 10, default);
        Assert.Equal(["Quem ganhou o jogo ontem?", "[FORA_DO_ESCOPO]"], history.Select(t => t.Content));
    }

    [Fact]
    public async Task Refusal_text_and_marker_are_configurable()
    {
        _llm.Reply = "<<OFF>>";

        var reply = await Create(FinancialDataResult.NotConfigured(), o =>
        {
            o.OutOfScopeMarker = "<<OFF>>";
            o.OutOfScopeReplyText = "Só falo de dinheiro.";
        }).ReplyAsync(Msg("Conta uma piada"), default);

        Assert.Equal("Só falo de dinheiro.", reply.Text);
    }

    [Fact]
    public async Task Finance_replies_are_not_flagged_out_of_scope() =>
        Assert.False((await Create(FinancialDataResult.NotConfigured()).ReplyAsync(Msg(), default)).IsOutOfScope);

    [Fact]
    public async Task Very_long_user_messages_are_truncated()
    {
        await Create(FinancialDataResult.NotConfigured(), o => o.MaxIncomingCharacters = 100)
            .ReplyAsync(Msg(new string('a', 5000)), default);

        Assert.True(_llm.Calls.Single()[^1].Text!.Length < 120);
    }
}
