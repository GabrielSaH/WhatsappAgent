using System.ComponentModel.DataAnnotations;

namespace FinanceAgent.Infrastructure.Llm;

/// <summary>Which llama.cpp native build to load.</summary>
public enum LlamaBackend
{
    /// <summary>CPU only (AVX2 build on this laptop).</summary>
    Cpu,

    /// <summary>GPU through Vulkan (works with Intel Iris Xe / AMD / NVIDIA). Requires GpuLayerCount &gt; 0.</summary>
    Vulkan,
}

/// <summary>
/// Settings of the in-process LLM. Bound from the "Llm" configuration section.
/// The values in appsettings.json were measured on the development notebook (Intel i5-1235U, 16 GB, Iris Xe)
/// with tools/FinanceAgent.Benchmark — see docs/PERFORMANCE_TUNING.md. The defaults below are safe CPU-only values.
/// </summary>
public sealed class LlamaSharpOptions
{
    public const string SectionName = "Llm";

    /// <summary>
    /// Path to the GGUF model. Relative paths are searched upward from the working directory and the app folder,
    /// so "models/x.gguf" works whether the app is started from the repo root or from the project folder.
    /// </summary>
    [Required]
    public string ModelPath { get; set; } = "models/Qwen3-4B-Instruct-2507-Q4_K_M.gguf";

    public LlamaBackend Backend { get; set; } = LlamaBackend.Cpu;

    /// <summary>
    /// Context window in tokens (prompt + reply). Bigger = more history fits, but more RAM for the KV cache
    /// and slower attention. 4096 fits persona + data + 6 messages + a 350-token reply.
    /// </summary>
    [Range(512, 32768)]
    public uint ContextSize { get; set; } = 4096;

    /// <summary>Threads used while generating tokens (memory-bandwidth bound). Null = LLamaSharp default.</summary>
    [Range(1, 256)]
    public int? Threads { get; set; }

    /// <summary>Threads used while reading the prompt (compute bound). Null = same as <see cref="Threads"/>.</summary>
    [Range(1, 256)]
    public int? BatchThreads { get; set; }

    /// <summary>Logical batch: max prompt tokens submitted per decode call.</summary>
    [Range(32, 8192)]
    public uint BatchSize { get; set; } = 512;

    /// <summary>Physical micro-batch. Null = llama.cpp default.</summary>
    [Range(32, 8192)]
    public uint? UBatchSize { get; set; }

    /// <summary>Layers offloaded to the GPU (Vulkan backend only). 99 = all layers.</summary>
    [Range(0, 999)]
    public int GpuLayerCount { get; set; }

    /// <summary>
    /// Keep the KV cache between calls and only process the part of each prompt that changed
    /// (see LlamaInferenceEngine). Huge win on CPU: the persona/rules prefix is computed once, not per message.
    /// </summary>
    public bool PromptCaching { get; set; } = true;

    /// <summary>Load the model and run a 1-token generation at startup so the first user doesn't wait for it.</summary>
    public bool WarmupOnStartup { get; set; } = true;

    /// <summary>Forward llama.cpp's own log lines (very verbose) to the .NET logger at Debug level.</summary>
    public bool NativeLogging { get; set; }
}
