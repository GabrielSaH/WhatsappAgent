using FinanceAgent.Application.Agent.Prompting;
using FinanceAgent.Domain.Finance;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FinanceAgent.Infrastructure.Llm;

/// <summary>
/// Runs once, in the background, right after startup:
/// <list type="number">
///   <item>loads the model (pages the weights into RAM / GPU memory, initialises the native backend);</item>
///   <item>runs a 1-token generation with the REAL system prompt, so the persona/rules block is already in the
///         KV cache (see LlamaInferenceEngine) and even the very first WhatsApp user gets a fast answer.</item>
/// </list>
/// The HTTP API is already accepting requests meanwhile; messages simply wait in the queue.
/// </summary>
internal sealed partial class ModelWarmupService(
    LlamaModelHost host,
    IChatClient chatClient,
    IPromptBuilder promptBuilder,
    IOptions<LlamaSharpOptions> options,
    ILogger<ModelWarmupService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.WarmupOnStartup) return;

        try
        {
            await host.GetWeightsAsync(stoppingToken);
            var started = DateTime.UtcNow;
            var prompt = promptBuilder.Build(new PromptInput("Oi", [], FinancialDataResult.NotConfigured(), null));
            await chatClient.GetResponseAsync(prompt, new ChatOptions { MaxOutputTokens = 1, Temperature = 0 }, stoppingToken);
            LogWarm((DateTime.UtcNow - started).TotalSeconds);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        catch (Exception ex)
        {
            // Not fatal: the health endpoint reports the failure and each request will retry the load.
            LogWarmupFailed(ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "LLM warm-up finished in {Seconds:F1}s (system prompt pre-cached) — agent ready")]
    private partial void LogWarm(double seconds);

    [LoggerMessage(Level = LogLevel.Error, Message = "LLM warm-up failed")]
    private partial void LogWarmupFailed(Exception ex);
}
