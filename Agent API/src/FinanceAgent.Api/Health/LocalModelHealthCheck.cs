using FinanceAgent.Infrastructure.Llm;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace FinanceAgent.Api.Health;

/// <summary>Reports whether the local LLM is loaded (Healthy), still loading (Degraded) or failed (Unhealthy).</summary>
internal sealed class LocalModelHealthCheck(LlamaModelHost host) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var data = new Dictionary<string, object> { ["model"] = host.ModelId, ["state"] = host.State.ToString() };
        if (host.NativeLibraryDescription is { } native) data["native"] = native;

        return Task.FromResult(host.State switch
        {
            ModelLoadState.Loaded => HealthCheckResult.Healthy("Model loaded", data),
            ModelLoadState.Failed => HealthCheckResult.Unhealthy(host.LoadError, data: data),
            _ => HealthCheckResult.Degraded("Model is loading", data: data),
        });
    }
}
