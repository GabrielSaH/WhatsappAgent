namespace FinanceAgent.Domain.Finance;

/// <summary>Why the agent does (or does not) have the user's financial data for this message.</summary>
public enum FinancialDataStatus
{
    /// <summary>Data was retrieved; the agent answers based on it.</summary>
    Available,

    /// <summary>No DB API is configured (current state of the project).</summary>
    NotConfigured,

    /// <summary>A DB API is configured but the call failed (timeout, 5xx, network...).</summary>
    Unreachable,

    /// <summary>The DB API answered, but has no record for this user.</summary>
    UserNotFound,
}

/// <summary>
/// Result of asking the financial data source for a user's snapshot.
/// Modelled as a result object (not exceptions) because "no data" is an expected, normal outcome
/// that the agent must handle gracefully.
/// </summary>
public sealed record FinancialDataResult(FinancialDataStatus Status, FinancialSnapshot? Snapshot, string? Detail = null)
{
    public bool HasData => Status == FinancialDataStatus.Available && Snapshot is not null;

    public static FinancialDataResult Available(FinancialSnapshot snapshot) => new(FinancialDataStatus.Available, snapshot);
    public static FinancialDataResult NotConfigured() => new(FinancialDataStatus.NotConfigured, null, "Financial DB API is not configured.");
    public static FinancialDataResult Unreachable(string detail) => new(FinancialDataStatus.Unreachable, null, detail);
    public static FinancialDataResult UserNotFound(string? detail = null) =>
        new(FinancialDataStatus.UserNotFound, null, detail ?? "User has no record in the financial DB.");
}
