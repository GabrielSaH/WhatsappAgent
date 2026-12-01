using System.Diagnostics;
using LLama;
using LLama.Common;
using LLama.Native;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FinanceAgent.Infrastructure.Llm;

public enum ModelLoadState
{
    NotLoaded,
    Loading,
    Loaded,
    Failed,
}

/// <summary>
/// Owns the model weights (≈2.5 GB, memory-mapped). Loaded once, shared by every request, freed on shutdown.
/// Loading is lazy and thread-safe: the first caller triggers it, concurrent callers wait for the same load.
/// </summary>
public sealed partial class LlamaModelHost : IDisposable
{
    private readonly LlamaSharpOptions _options;
    private readonly ILogger<LlamaModelHost> _logger;
    private readonly SemaphoreSlim _loadGate = new(1, 1);
    private LLamaWeights? _weights;

    public LlamaModelHost(IOptions<LlamaSharpOptions> options, ILogger<LlamaModelHost> logger)
    {
        _options = options.Value;
        _logger = logger;
        ModelId = Path.GetFileNameWithoutExtension(_options.ModelPath);
    }

    public ModelLoadState State { get; private set; } = ModelLoadState.NotLoaded;
    public string? LoadError { get; private set; }
    public string ModelId { get; }

    /// <summary>Parameters used to create every inference context (threads, context size, batch...).</summary>
    public ModelParams? Parameters { get; private set; }

    /// <summary>Description of the native llama.cpp library that was actually loaded (CPU/Vulkan, AVX level).</summary>
    public string? NativeLibraryDescription { get; private set; }

    public async Task<LLamaWeights> GetWeightsAsync(CancellationToken cancellationToken)
    {
        if (_weights is not null) return _weights;

        await _loadGate.WaitAsync(cancellationToken);
        try
        {
            if (_weights is not null) return _weights;

            State = ModelLoadState.Loading;
            LlamaNativeBootstrapper.EnsureConfigured(_options, _logger);

            var path = ModelPathResolver.Resolve(_options.ModelPath);
            Parameters = BuildParameters(path, _options);

            var sw = Stopwatch.StartNew();
            _weights = await LLamaWeights.LoadFromFileAsync(Parameters, cancellationToken);

            NativeLibraryDescription = NativeApi.GetLoadedNativeLibrary(NativeLibraryName.LLama)?.Metadata?.ToString();
            State = ModelLoadState.Loaded;
            LogLoaded(Path.GetFileName(path), sw.Elapsed.TotalSeconds, _weights.SizeInBytes / 1024d / 1024 / 1024,
                _options.Backend, Parameters.Threads, Parameters.BatchThreads, Parameters.GpuLayerCount, NativeLibraryDescription);
            return _weights;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            State = ModelLoadState.Failed;
            LoadError = ex.Message;
            LogLoadFailed(ex);
            throw;
        }
        finally
        {
            _loadGate.Release();
        }
    }

    internal static ModelParams BuildParameters(string path, LlamaSharpOptions o) => new(path)
    {
        ContextSize = o.ContextSize,
        Threads = o.Threads,
        BatchThreads = o.BatchThreads ?? o.Threads,
        BatchSize = o.BatchSize,
        UBatchSize = o.UBatchSize ?? Math.Min(512u, o.BatchSize),
        GpuLayerCount = o.Backend == LlamaBackend.Vulkan ? o.GpuLayerCount : 0,
    };

    public void Dispose()
    {
        _weights?.Dispose();
        _loadGate.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Loaded {Model} in {Seconds:F1}s ({SizeGb:F2} GB) backend={Backend} threads={Threads} batchThreads={BatchThreads} gpuLayers={GpuLayers} native={Native}")]
    private partial void LogLoaded(string model, double seconds, double sizeGb, LlamaBackend backend, int? threads,
        int? batchThreads, int gpuLayers, string? native);

    [LoggerMessage(Level = LogLevel.Critical, Message = "Failed to load the LLM model")]
    private partial void LogLoadFailed(Exception ex);
}
