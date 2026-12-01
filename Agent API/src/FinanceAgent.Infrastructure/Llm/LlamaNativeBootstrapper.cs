using LLama.Native;
using Microsoft.Extensions.Logging;

namespace FinanceAgent.Infrastructure.Llm;

/// <summary>
/// Chooses the llama.cpp native library (CPU or Vulkan) before anything else touches LLamaSharp.
/// Both backend packages are referenced; without this, LLamaSharp would auto-pick Vulkan whenever a
/// Vulkan driver exists — not always the fastest choice on an integrated GPU.
/// </summary>
internal static class LlamaNativeBootstrapper
{
    private static readonly Lock Gate = new();
    private static bool _configured;

    public static void EnsureConfigured(LlamaSharpOptions options, ILogger logger)
    {
        lock (Gate)
        {
            if (_configured) return;

            var config = NativeLibraryConfig.All
                .WithCuda(false)
                .WithVulkan(options.Backend == LlamaBackend.Vulkan)
                .WithAutoFallback(true); // if Vulkan can't load, fall back to CPU instead of crashing

            if (options.NativeLogging)
            {
                config.WithLogCallback((level, message) =>
                {
                    var msg = message.TrimEnd();
                    if (msg.Length == 0) return;
                    logger.Log(level switch
                    {
                        LLamaLogLevel.Error => LogLevel.Error,
                        LLamaLogLevel.Warning => LogLevel.Warning,
                        _ => LogLevel.Debug,
                    }, "[llama.cpp] {Message}", msg);
                });
            }
            else
            {
                // Silence llama.cpp's console output except real problems.
                config.WithLogCallback((level, message) =>
                {
                    if (level is LLamaLogLevel.Error) logger.LogError("[llama.cpp] {Message}", message.TrimEnd());
                });
            }

            _configured = true;
        }
    }
}
