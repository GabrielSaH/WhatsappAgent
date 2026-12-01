using System.Collections.Concurrent;
using FinanceAgent.Application.Abstractions;
using FinanceAgent.Domain.Finance;
using Microsoft.Extensions.Options;

namespace FinanceAgent.Infrastructure.FinancialData;

/// <summary>
/// Decorator: wraps another provider and caches successful snapshots for a short time.
/// Failures are never cached, so the agent picks up the DB as soon as it comes back.
/// </summary>
internal sealed class CachingFinancialDataProvider(
    IFinancialDataProvider inner,
    IOptions<FinancialDataOptions> options,
    TimeProvider time) : IFinancialDataProvider
{
    private readonly ConcurrentDictionary<string, (DateTimeOffset Expires, FinancialDataResult Result)> _cache = new();

    public async Task<FinancialDataResult> GetSnapshotAsync(string userId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (_cache.TryGetValue(userId, out var hit) && hit.Expires > now)
            return hit.Result;

        var result = await inner.GetSnapshotAsync(userId, cancellationToken);
        if (result.HasData)
            _cache[userId] = (now.AddSeconds(options.Value.CacheSeconds), result);
        else
            _cache.TryRemove(userId, out _);

        return result;
    }
}
