using FinanceAgent.Application.Abstractions;
using FinanceAgent.Domain.Finance;

namespace FinanceAgent.Infrastructure.FinancialData;

/// <summary>Null-object provider used while the DB API does not exist: always "not configured".</summary>
internal sealed class NotConfiguredFinancialDataProvider : IFinancialDataProvider
{
    public Task<FinancialDataResult> GetSnapshotAsync(string userId, CancellationToken cancellationToken) =>
        Task.FromResult(FinancialDataResult.NotConfigured());
}
