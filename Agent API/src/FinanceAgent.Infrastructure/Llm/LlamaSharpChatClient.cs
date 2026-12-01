using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using LLama;
using LLama.Native;
using LLama.Transformers;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FinanceAgent.Infrastructure.Llm;

/// <summary>
/// Adapter: exposes the in-process llama.cpp model (via LLamaSharp) as a standard
/// <see cref="IChatClient"/> from Microsoft.Extensions.AI. The rest of the application only sees
/// <see cref="IChatClient"/>, so the model could be replaced by Ollama, OpenAI, Azure, etc. with no code change
/// outside this folder.
/// </summary>
/// <remarks>
/// Per call:
/// <list type="number">
///   <item>render the messages with the model's OWN chat template, read from the GGUF file (ChatML for Qwen);</item>
///   <item>tokenize and guard the context window (drop oldest history if prompt + reply would not fit);</item>
///   <item>run <see cref="LlamaInferenceEngine"/> (prefill with KV-cache reuse, then token-by-token sampling);</item>
///   <item>stream the text and finally report token usage and speed.</item>
/// </list>
/// A semaphore allows ONE inference at a time: on a laptop two parallel generations would each run at about
/// half speed (memory bandwidth is the bottleneck) and need a second KV cache. Queuing is strictly better.
/// </remarks>
public sealed partial class LlamaSharpChatClient : IChatClient
{
    private const int DefaultMaxTokens = 512;

    private readonly LlamaModelHost _host;
    private readonly LlamaSharpOptions _options;
    private readonly ILogger<LlamaSharpChatClient> _logger;
    private readonly LlamaInferenceEngine _engine;
    private readonly SemaphoreSlim _inferenceGate = new(1, 1);

    public LlamaSharpChatClient(LlamaModelHost host, IOptions<LlamaSharpOptions> options, ILogger<LlamaSharpChatClient> logger)
    {
        _host = host;
        _options = options.Value;
        _logger = logger;
        _engine = new LlamaInferenceEngine(logger);
    }

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        return await GetStreamingResponseAsync(messages, options, cancellationToken).ToChatResponseAsync(cancellationToken);
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var weights = await _host.GetWeightsAsync(cancellationToken);
        var parameters = _host.Parameters!;
        var contextSize = (int)parameters.ContextSize!.Value;

        var queued = Stopwatch.StartNew();
        await _inferenceGate.WaitAsync(cancellationToken);
        try
        {
            var waited = queued.Elapsed;
            var requestedMax = options?.MaxOutputTokens ?? DefaultMaxTokens;
            var prompt = RenderPrompt(weights, messages.ToList(), requestedMax, contextSize);

            var request = new GenerationRequest(
                MaxTokens: Math.Min(requestedMax, contextSize - prompt.Length),
                Temperature: options?.Temperature ?? 0.7f,
                TopP: options?.TopP ?? 0.9f,
                TopK: options?.TopK ?? 40,
                Seed: options?.Seed is { } seed ? (uint)seed : (uint)Random.Shared.Next(),
                StopSequences: options?.StopSequences?.ToArray() ?? [],
                ReuseCache: _options.PromptCaching);

            var stats = new GenerationStats();
            var responseId = Guid.NewGuid().ToString("N");

            await foreach (var piece in _engine.GenerateAsync(weights, parameters, prompt, request, stats, cancellationToken))
            {
                if (piece.Length == 0) continue; // half of a multi-byte character; arrives with the next token
                yield return new ChatResponseUpdate(ChatRole.Assistant, piece)
                {
                    ResponseId = responseId,
                    MessageId = responseId,
                    ModelId = _host.ModelId,
                };
            }

            var newTokens = stats.PromptTokens - stats.ReusedTokens;
            LogInference(stats.PromptTokens, stats.ReusedTokens, newTokens, stats.Prefill.TotalSeconds,
                newTokens / Math.Max(stats.Prefill.TotalSeconds, 1e-6), stats.GeneratedTokens,
                stats.GeneratedTokens / Math.Max(stats.Decode.TotalSeconds, 1e-6), waited.TotalSeconds);

            yield return new ChatResponseUpdate
            {
                Role = ChatRole.Assistant,
                ResponseId = responseId,
                MessageId = responseId,
                ModelId = _host.ModelId,
                FinishReason = stats.ReachedEndOfTurn ? ChatFinishReason.Stop : ChatFinishReason.Length,
                Contents =
                [
                    new UsageContent(new UsageDetails
                    {
                        InputTokenCount = stats.PromptTokens,
                        CachedInputTokenCount = stats.ReusedTokens,
                        OutputTokenCount = stats.GeneratedTokens,
                        TotalTokenCount = stats.PromptTokens + stats.GeneratedTokens,
                    }),
                ],
            };
        }
        finally
        {
            _inferenceGate.Release();
        }
    }

    /// <summary>Discards the cached context (used by the benchmark when switching thread counts).</summary>
    internal void ResetCache()
    {
        _inferenceGate.Wait();
        try { _engine.Reset(); }
        finally { _inferenceGate.Release(); }
    }

    /// <summary>
    /// Applies the model's chat template, tokenizes, and makes sure prompt + reply fit in the context window by
    /// dropping the oldest non-system messages first (the system prompt and the newest message are always kept).
    /// </summary>
    internal LLamaToken[] RenderPrompt(LLamaWeights weights, List<ChatMessage> messages, int maxReplyTokens, int contextSize)
    {
        while (true)
        {
            var template = new LLamaTemplate(weights) { AddAssistant = true };
            foreach (var m in messages)
            {
                if (m.Role == ChatRole.System || m.Role == ChatRole.User || m.Role == ChatRole.Assistant)
                    template.Add(m.Role.Value, m.Text);
            }

            var text = PromptTemplateTransformer.ToModelPrompt(template);
            var tokens = weights.Tokenize(text, true, true, Encoding.UTF8);

            // Leave room for the reply (capped at 1/4 of the window so a huge MaxTokens can't evict all history).
            var budget = contextSize - Math.Min(maxReplyTokens, contextSize / 4);
            if (tokens.Length <= budget) return tokens;

            var oldest = messages.FindIndex(m => m.Role != ChatRole.System);
            if (oldest < 0 || oldest == messages.Count - 1)
            {
                if (tokens.Length < contextSize - 32) return tokens;
                throw new InvalidOperationException(
                    $"Prompt has {tokens.Length} tokens and does not fit the {contextSize}-token context window. " +
                    "Increase Llm:ContextSize or shorten the system prompt / financial data block.");
            }

            LogTrimmedHistory(tokens.Length, budget);
            messages.RemoveAt(oldest);
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is not null ? null
        : serviceType == typeof(ChatClientMetadata) ? new ChatClientMetadata("llama.cpp (LLamaSharp)", null, _host.ModelId)
        : serviceType.IsInstanceOfType(this) ? this
        : null;

    public void Dispose()
    {
        _engine.Dispose();
        _inferenceGate.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "LLM: prompt {PromptTokens} tok ({Reused} reused from cache, {New} new) prefilled in {PrefillSeconds:F1}s ({PrefillRate:F0} tok/s); generated {Generated} tok at {DecodeRate:F1} tok/s; waited {QueuedSeconds:F1}s for the model")]
    private partial void LogInference(int promptTokens, int reused, int @new, double prefillSeconds, double prefillRate,
        int generated, double decodeRate, double queuedSeconds);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Prompt of {Tokens} tokens exceeds budget {Budget}; dropping oldest history message")]
    private partial void LogTrimmedHistory(int tokens, int budget);
}
