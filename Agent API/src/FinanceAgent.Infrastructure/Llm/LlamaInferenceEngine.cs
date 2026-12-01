using System.Diagnostics;
using System.Runtime.CompilerServices;
using LLama;
using LLama.Common;
using LLama.Exceptions;
using LLama.Native;
using LLama.Sampling;
using Microsoft.Extensions.Logging;

namespace FinanceAgent.Infrastructure.Llm;

/// <summary>Sampling settings for one generation.</summary>
internal sealed record GenerationRequest(
    int MaxTokens,
    float Temperature,
    float TopP,
    int TopK,
    uint Seed,
    IReadOnlyList<string> StopSequences,
    bool ReuseCache);

/// <summary>Filled in by the engine while generating; read by the caller afterwards.</summary>
internal sealed class GenerationStats
{
    public int PromptTokens { get; set; }
    public int ReusedTokens { get; set; }
    public int GeneratedTokens { get; set; }
    public TimeSpan Prefill { get; set; }
    public TimeSpan Decode { get; set; }
    public bool ReachedEndOfTurn { get; set; }
}

/// <summary>
/// The token-level generation loop, with <b>prompt (KV-cache) reuse</b>.
/// </summary>
/// <remarks>
/// <para>
/// An LLM turns every prompt token into key/value vectors (the "KV cache") before it can write the first word —
/// the <i>prefill</i>. On this laptop's CPU that costs ~30 tokens/s, so a 1 400-token prompt takes ~45 s.
/// </para>
/// <para>
/// But consecutive prompts are mostly identical: the persona + rules (+ the "no data" block while the DB API does
/// not exist) are the same for every user, and within one conversation each prompt is the previous prompt plus the
/// previous answer plus one new message. So this engine keeps ONE llama.cpp context alive between calls,
/// remembers which tokens its KV cache currently holds, and for a new prompt:
/// </para>
/// <list type="number">
///   <item>finds the longest common prefix between the cached tokens and the new prompt;</item>
///   <item>deletes only the KV entries after that point (<c>llama_memory_seq_rm</c>);</item>
///   <item>runs the prefill only for the new suffix;</item>
///   <item>samples tokens one by one until end-of-turn or the token limit.</item>
/// </list>
/// This is the same technique llama-server calls "cache_prompt". Not thread-safe: the caller serialises access.
/// </remarks>
internal sealed class LlamaInferenceEngine(ILogger logger) : IDisposable
{
    private LLamaContext? _context;

    /// <summary>Tokens whose K/V currently live in the context memory (sequence 0), in position order.</summary>
    private readonly List<LLamaToken> _cached = [];

    /// <summary>Drops the context (e.g. after changing thread settings). The next call creates a fresh one.</summary>
    public void Reset()
    {
        _context?.Dispose();
        _context = null;
        _cached.Clear();
    }

    public async IAsyncEnumerable<string> GenerateAsync(
        LLamaWeights weights,
        ModelParams parameters,
        IReadOnlyList<LLamaToken> prompt,
        GenerationRequest request,
        GenerationStats stats,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (prompt.Count == 0) yield break;

        _context ??= weights.CreateContext(parameters, logger);
        var ctx = _context;
        var seq = LLamaSeqId.Zero;
        var completed = false;

        try
        {
            // ---- 1. Reuse the common prefix -------------------------------------------------------------
            var reuse = request.ReuseCache ? CommonPrefixLength(_cached, prompt) : 0;
            if (reuse == prompt.Count) reuse--; // at least one token must be decoded to get fresh logits

            // Always drop everything after the reused prefix (also clears leftovers of an interrupted call).
            ctx.NativeHandle.MemorySequenceRemove(seq, reuse, -1);
            _cached.RemoveRange(reuse, _cached.Count - reuse);
            stats.PromptTokens = prompt.Count;
            stats.ReusedTokens = reuse;

            // ---- 2. Prefill the new suffix in chunks of BatchSize ---------------------------------------
            var sw = Stopwatch.StartNew();
            var batch = new LLamaBatch();
            var batchSize = (int)ctx.BatchSize;
            for (var start = reuse; start < prompt.Count; start += batchSize)
            {
                batch.Clear();
                var end = Math.Min(start + batchSize, prompt.Count);
                for (var i = start; i < end; i++)
                    batch.Add(prompt[i], i, seq, logits: i == prompt.Count - 1); // logits only for the last token

                await DecodeOrThrow(ctx, batch, cancellationToken);
                for (var i = start; i < end; i++) _cached.Add(prompt[i]);
            }
            stats.Prefill = sw.Elapsed;

            // ---- 3. Generate ----------------------------------------------------------------------------
            using var sampler = new DefaultSamplingPipeline
            {
                Temperature = request.Temperature,
                TopP = request.TopP,
                TopK = request.TopK,
                MinP = 0.05f,
                RepeatPenalty = 1.05f,
                Seed = request.Seed,
            };
            var decoder = new StreamingTokenDecoder(ctx);
            var text = new System.Text.StringBuilder();
            var logitsIndex = batch.TokenCount - 1;
            var position = prompt.Count;

            for (var n = 0; n < request.MaxTokens && position < ctx.ContextSize; n++)
            {
                var token = sampler.Sample(ctx.NativeHandle, logitsIndex);
                if (token.IsEndOfGeneration(weights.Vocab))
                {
                    stats.ReachedEndOfTurn = true;
                    break;
                }

                stats.GeneratedTokens++;
                decoder.Add(token);
                var piece = decoder.Read();
                text.Append(piece);
                if (request.StopSequences.Count > 0 && EndsWithStop(text, request.StopSequences))
                {
                    stats.ReachedEndOfTurn = true;
                    break;
                }
                yield return piece;

                // Feed the sampled token back so the model can predict the next one.
                batch.Clear();
                batch.Add(token, position++, seq, logits: true);
                await DecodeOrThrow(ctx, batch, cancellationToken);
                _cached.Add(token);
                logitsIndex = 0;
            }

            stats.Decode = sw.Elapsed - stats.Prefill;
            completed = true;
        }
        finally
        {
            // Cancelled / failed / abandoned mid-way: the KV cache may hold entries not tracked in _cached.
            // Step 1 always removes everything after the reused prefix, so trimming the list is enough,
            // but be conservative and start clean.
            if (!completed) _cached.Clear();
        }
    }

    internal static int CommonPrefixLength(IReadOnlyList<LLamaToken> a, IReadOnlyList<LLamaToken> b)
    {
        var max = Math.Min(a.Count, b.Count);
        var i = 0;
        while (i < max && a[i] == b[i]) i++;
        return i;
    }

    private static bool EndsWithStop(System.Text.StringBuilder text, IReadOnlyList<string> stops)
    {
        var s = text.ToString();
        return stops.Any(stop => stop.Length > 0 && s.Contains(stop, StringComparison.Ordinal));
    }

    private static async Task DecodeOrThrow(LLamaContext ctx, LLamaBatch batch, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = await ctx.DecodeAsync(batch, cancellationToken);
        if (result != DecodeResult.Ok)
            throw new LLamaDecodeError(result);
    }

    public void Dispose() => Reset();
}
