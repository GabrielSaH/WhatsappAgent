using FinanceAgent.Domain.Finance;

namespace FinanceAgent.Application.Abstractions;

/// <summary>
/// Port to the user's financial data (the future "DB API").
/// Implementations must NOT throw for expected situations (not configured, offline, unknown user):
/// they return a <see cref="FinancialDataResult"/> with the matching status instead.
/// </summary>
public interface IFinancialDataProvider
{
    /// <param name="userId">
    /// The WhatsApp user id (normally the phone number). The DB API is queried with the phone number only; see
    /// <see cref="FinanceAgent.Domain.Messaging.PhoneNumber"/>.
    /// </param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    Task<FinancialDataResult> GetSnapshotAsync(string userId, CancellationToken cancellationToken);
}
