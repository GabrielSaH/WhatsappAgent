using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace FinanceAgent.Tests.Fakes;

/// <summary>Stands in for the LLM: returns a canned reply (or throws) and records what it was asked.</summary>
public sealed class FakeChatClient : IChatClient
{
    public string Reply { get; set; } = "Resposta de teste.";
    public Exception? Throw { get; set; }
    public List<IReadOnlyList<ChatMessage>> Calls { get; } = [];
    public ChatOptions? LastOptions { get; private set; }

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        lock (Calls) Calls.Add(messages.ToList());
        LastOptions = options;
        if (Throw is not null) throw Throw;
        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, Reply))
        {
            Usage = new UsageDetails { InputTokenCount = 100, OutputTokenCount = 20 },
        });
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken);
        yield return new ChatResponseUpdate(ChatRole.Assistant, response.Text);
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;
    public void Dispose() { }
}
