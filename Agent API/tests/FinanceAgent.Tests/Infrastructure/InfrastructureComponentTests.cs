using FinanceAgent.Domain.Conversations;
using FinanceAgent.Domain.Finance;
using FinanceAgent.Infrastructure.Conversations;
using FinanceAgent.Infrastructure.FinancialData;
using FinanceAgent.Infrastructure.Llm;
using FinanceAgent.Infrastructure.Messaging;
using FinanceAgent.Tests.Fakes;
using LLama.Native;
using Microsoft.Extensions.Options;

namespace FinanceAgent.Tests.Infrastructure;

public class InfrastructureComponentTests
{
    [Fact]
    public async Task Conversation_store_trims_and_never_starts_with_an_assistant_message()
    {
        var time = new FixedTimeProvider(TestData.Now);
        var store = new InMemoryConversationStore(Options.Create(new ConversationStoreOptions { MaxStoredMessages = 4 }), time);
        for (var i = 1; i <= 3; i++)
            await store.AppendAsync("u", [new(ConversationRole.User, $"q{i}", time.Now), new(ConversationRole.Assistant, $"a{i}", time.Now)], default);

        var all = await store.GetRecentAsync("u", 10, default);
        Assert.Equal(["q2", "a2", "q3", "a3"], all.Select(t => t.Content));

        var three = await store.GetRecentAsync("u", 3, default);
        Assert.Equal(["q3", "a3"], three.Select(t => t.Content)); // "a2" dropped: window must start with the user
    }

    [Fact]
    public async Task Conversation_store_forgets_idle_conversations()
    {
        var time = new FixedTimeProvider(TestData.Now);
        var store = new InMemoryConversationStore(Options.Create(new ConversationStoreOptions { IdleExpirationMinutes = 30 }), time);
        await store.AppendAsync("u", [new(ConversationRole.User, "oi", time.Now)], default);

        time.Now = time.Now.AddMinutes(31);

        Assert.Empty(await store.GetRecentAsync("u", 10, default));
    }

    [Fact]
    public void Deduplicator_accepts_each_id_once_inside_the_window()
    {
        var time = new FixedTimeProvider(TestData.Now);
        var dedup = new InMemoryMessageDeduplicator(Options.Create(new QueueOptions { DeduplicationWindowMinutes = 10 }), time);

        Assert.True(dedup.TryRegister("a"));
        Assert.False(dedup.TryRegister("a"));
        Assert.True(dedup.TryRegister("b"));

        time.Now = time.Now.AddMinutes(11);
        Assert.True(dedup.TryRegister("a"));
    }

    [Fact]
    public void Queue_rejects_when_full()
    {
        var queue = new ChannelIncomingMessageQueue(Options.Create(new QueueOptions { Capacity = 1 }));
        Assert.True(queue.TryEnqueue(new("1", "u", "x", TestData.Now)));
        Assert.False(queue.TryEnqueue(new("2", "u", "y", TestData.Now)));
        Assert.Equal(1, queue.Count);
    }

    [Fact]
    public async Task Caching_provider_caches_only_successes()
    {
        var time = new FixedTimeProvider(TestData.Now);
        var calls = 0;
        var result = FinancialDataResult.Unreachable("down");
        var inner = new DelegateProvider(() => { calls++; return result; });
        var cache = new CachingFinancialDataProvider(inner, Options.Create(new FinancialDataOptions { CacheSeconds = 60 }), time);

        await cache.GetSnapshotAsync("u", default);
        await cache.GetSnapshotAsync("u", default);
        Assert.Equal(2, calls); // failures are not cached

        result = FinancialDataResult.Available(TestData.Snapshot());
        await cache.GetSnapshotAsync("u", default);
        await cache.GetSnapshotAsync("u", default);
        Assert.Equal(3, calls); // success cached

        time.Now = time.Now.AddSeconds(61);
        await cache.GetSnapshotAsync("u", default);
        Assert.Equal(4, calls); // expired
    }

    [Fact]
    public void Sample_provider_returns_a_consistent_snapshot()
    {
        var s = SampleFinancialDataProvider.Build("u", TestData.Now);
        Assert.Equal("BRL", s.Currency);
        Assert.Equal(s.CurrentMonth!.Expenses, s.CurrentMonth.ExpensesByCategory.Values.Sum());
        Assert.All(s.RecentTransactions, t => Assert.True(t.Date <= DateOnly.FromDateTime(TestData.Now.UtcDateTime)));
    }

    [Theory]
    [InlineData(new[] { 1, 2, 3 }, new[] { 1, 2, 3, 4 }, 3)]
    [InlineData(new[] { 1, 2, 3 }, new[] { 1, 9, 3 }, 1)]
    [InlineData(new int[0], new[] { 1 }, 0)]
    [InlineData(new[] { 5, 6 }, new[] { 5, 6 }, 2)]
    public void Engine_finds_the_reusable_prompt_prefix(int[] cached, int[] prompt, int expected) =>
        Assert.Equal(expected, LlamaInferenceEngine.CommonPrefixLength(
            cached.Select(i => (LLamaToken)i).ToList(), prompt.Select(i => (LLamaToken)i).ToList()));

    [Fact]
    public void Model_parameters_only_offload_layers_on_vulkan()
    {
        var cpu = LlamaModelHost.BuildParameters("m.gguf", new LlamaSharpOptions { Backend = LlamaBackend.Cpu, GpuLayerCount = 99, Threads = 8 });
        var gpu = LlamaModelHost.BuildParameters("m.gguf", new LlamaSharpOptions { Backend = LlamaBackend.Vulkan, GpuLayerCount = 99, Threads = 4 });

        Assert.Equal(0, cpu.GpuLayerCount);
        Assert.Equal(8, cpu.BatchThreads); // defaults to Threads
        Assert.Equal(99, gpu.GpuLayerCount);
    }

    private sealed class DelegateProvider(Func<FinancialDataResult> f) : FinanceAgent.Application.Abstractions.IFinancialDataProvider
    {
        public Task<FinancialDataResult> GetSnapshotAsync(string userId, CancellationToken cancellationToken) => Task.FromResult(f());
    }
}
