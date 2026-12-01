namespace FinanceAgent.Domain.Finance;

// ---------------------------------------------------------------------------------------------
// The financial data model.
//
// This is ALSO the JSON contract that the (not yet implemented) financial DB API must return
// from   GET {BaseUrl}/users/{userId}/financial-snapshot
// Property names are serialized in camelCase. See docs/INTEGRATION_CONTRACTS.md.
//
// Convention: amounts are decimals in the snapshot currency; expenses in transactions are NEGATIVE.
// ---------------------------------------------------------------------------------------------

/// <summary>Everything the agent knows about a user's finances at a point in time.</summary>
public sealed record FinancialSnapshot(
    string UserId,
    string Currency,
    DateTimeOffset AsOf,
    IReadOnlyList<AccountBalance> Accounts,
    MonthlySummary? CurrentMonth,
    IReadOnlyList<Budget> Budgets,
    IReadOnlyList<FinancialGoal> Goals,
    IReadOnlyList<Investment> Investments,
    IReadOnlyList<Debt> Debts,
    IReadOnlyList<Transaction> RecentTransactions,
    MarketReference? Market = null)
{
    /// <summary>Sum of all account balances.</summary>
    public decimal TotalBalance => Accounts.Sum(a => a.Balance);
}

/// <summary>A bank / wallet account and its current balance.</summary>
/// <param name="Type">Free text, e.g. "checking", "savings", "wallet", "credit_card".</param>
public sealed record AccountBalance(string Name, string Type, decimal Balance);

/// <summary>Income vs. expenses for one month, with expenses broken down by category.</summary>
/// <param name="Month">First day of the month.</param>
public sealed record MonthlySummary(
    DateOnly Month,
    decimal Income,
    decimal Expenses,
    IReadOnlyDictionary<string, decimal> ExpensesByCategory)
{
    public decimal Net => Income - Expenses;
}

/// <summary>A spending limit for a category in the current month.</summary>
public sealed record Budget(string Category, decimal Limit, decimal Spent)
{
    public decimal Remaining => Limit - Spent;
    public decimal PercentUsed => Limit == 0 ? 0 : Math.Round(Spent / Limit * 100, 1);
}

/// <summary>A savings goal (e.g. emergency fund, trip, car).</summary>
public sealed record FinancialGoal(string Name, decimal TargetAmount, decimal CurrentAmount, DateOnly? Deadline)
{
    public decimal PercentComplete => TargetAmount == 0 ? 0 : Math.Round(CurrentAmount / TargetAmount * 100, 1);
}

/// <summary>An investment position.</summary>
/// <param name="Type">Free text, e.g. "Tesouro Selic", "CDB", "Ações", "FII".</param>
public sealed record Investment(string Name, string Type, decimal CurrentValue);

/// <summary>An outstanding debt.</summary>
/// <param name="MonthlyInterestRate">Percent per month, e.g. 2.5 means 2.5% a.m.</param>
public sealed record Debt(string Name, decimal OutstandingBalance, decimal MonthlyInterestRate, decimal MonthlyPayment);

/// <summary>A single transaction. Negative amount = money out.</summary>
public sealed record Transaction(DateOnly Date, string Description, string Category, decimal Amount);

/// <summary>
/// Current market reference rates (annual %, e.g. 15.0 = 15% a.a.). Optional, but strongly recommended: a small
/// local model's own knowledge of rates is outdated and unreliable, so it should read them from data.
/// </summary>
public sealed record MarketReference(
    decimal SelicAnnual,
    decimal CdiAnnual,
    decimal SavingsAnnual,
    decimal InflationIpca12Months,
    DateOnly AsOf);
