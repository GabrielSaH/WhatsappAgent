using FinanceAgent.Application.Abstractions;
using FinanceAgent.Domain.Finance;

namespace FinanceAgent.Infrastructure.FinancialData;

/// <summary>
/// Returns the same fictitious financial profile for every user. Lets you demonstrate (and test) how the agent
/// behaves once the DB API exists, before it is built. NEVER enable in production.
/// </summary>
internal sealed class SampleFinancialDataProvider(TimeProvider time) : IFinancialDataProvider
{
    public Task<FinancialDataResult> GetSnapshotAsync(string userId, CancellationToken cancellationToken) =>
        Task.FromResult(FinancialDataResult.Available(Build(userId, time.GetUtcNow())));

    internal static FinancialSnapshot Build(string userId, DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var month = new DateOnly(today.Year, today.Month, 1);
        DateOnly Day(int d) => month.AddDays(Math.Min(d, today.Day) - 1);

        return new FinancialSnapshot(
            UserId: userId,
            Currency: "BRL",
            AsOf: now,
            Accounts:
            [
                new AccountBalance("Conta corrente", "corrente", 1_850.40m),
                new AccountBalance("Poupança", "poupança", 3_200.00m),
            ],
            CurrentMonth: new MonthlySummary(month, Income: 5_200.00m, Expenses: 4_310.75m,
                new Dictionary<string, decimal>
                {
                    ["Moradia"] = 1_600.00m,
                    ["Alimentação"] = 1_120.35m,
                    ["Transporte"] = 480.00m,
                    ["Lazer"] = 610.40m,
                    ["Assinaturas"] = 150.00m,
                    ["Saúde"] = 350.00m,
                }),
            Budgets:
            [
                new Budget("Alimentação", 1_000.00m, 1_120.35m),
                new Budget("Lazer", 500.00m, 610.40m),
                new Budget("Transporte", 600.00m, 480.00m),
            ],
            Goals:
            [
                new FinancialGoal("Reserva de emergência", 15_000.00m, 3_200.00m, new DateOnly(today.Year + 1, 12, 1)),
            ],
            Investments:
            [
                new Investment("Tesouro Selic", "Tesouro Direto", 2_000.00m),
            ],
            Debts:
            [
                new Debt("Cartão de crédito (rotativo)", 2_400.00m, 12.5m, 300.00m),
            ],
            RecentTransactions:
            [
                new Transaction(Day(1), "Salário", "Receita", 5_200.00m),
                new Transaction(Day(5), "Aluguel", "Moradia", -1_600.00m),
                new Transaction(Day(8), "Supermercado", "Alimentação", -412.90m),
                new Transaction(Day(12), "Aplicativo de transporte", "Transporte", -86.50m),
                new Transaction(Day(15), "Restaurante", "Lazer", -189.00m),
                new Transaction(Day(18), "Farmácia", "Saúde", -127.30m),
                new Transaction(Day(20), "Streaming", "Assinaturas", -55.90m),
            ],
            // Illustrative values only — the real DB API should provide current rates.
            Market: new MarketReference(SelicAnnual: 15.0m, CdiAnnual: 14.9m, SavingsAnnual: 8.3m,
                InflationIpca12Months: 4.7m, AsOf: today));
    }
}
