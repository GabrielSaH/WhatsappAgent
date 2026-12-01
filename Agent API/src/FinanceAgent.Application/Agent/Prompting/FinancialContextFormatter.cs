using System.Globalization;
using System.Text;
using FinanceAgent.Domain.Finance;

namespace FinanceAgent.Application.Agent.Prompting;

/// <summary>
/// Turns a <see cref="FinancialSnapshot"/> into a compact, human-readable text block for the prompt.
/// </summary>
/// <remarks>
/// Why text and not raw JSON: every prompt token costs time (≈ 33 ms on this laptop's CPU, ≈ 10 ms on its iGPU).
/// A bullet list needs far fewer tokens than JSON (no braces, quotes or repeated keys) and small models read it
/// more reliably.
/// Lists are capped so a user with thousands of transactions cannot blow up the context window.
/// </remarks>
public sealed class FinancialContextFormatter
{
    internal const int MaxTransactions = 10;
    internal const int MaxCategories = 8;

    public string Format(FinancialSnapshot s, CultureInfo culture)
    {
        string Money(decimal v) => FormatMoney(v, s.Currency, culture);
        var sb = new StringBuilder();

        sb.AppendLine("# DADOS FINANCEIROS DO USUÁRIO");
        // Date only: minute precision is useless to the model and would change the prompt (and invalidate the
        // KV cache) on every message even when the data itself did not change.
        sb.AppendLine($"STATUS: DISPONÍVEL. Dados reais do banco de dados, atualizados em {s.AsOf.ToString("dd/MM/yyyy", culture)}.");
        sb.AppendLine("Use estes números para responder. Não invente valores que não estejam aqui.");

        if (s.Accounts.Count > 0)
        {
            sb.AppendLine().AppendLine($"## Contas (saldo total: {Money(s.TotalBalance)})");
            foreach (var a in s.Accounts)
                sb.AppendLine($"- {a.Name} ({a.Type}): {Money(a.Balance)}");
        }

        if (s.CurrentMonth is { } m)
        {
            var monthName = m.Month.ToDateTime(TimeOnly.MinValue).ToString("MMMM/yyyy", culture);
            sb.AppendLine().AppendLine($"## Mês atual ({monthName})");
            sb.AppendLine($"- Receitas: {Money(m.Income)}");
            sb.AppendLine($"- Despesas: {Money(m.Expenses)}");
            sb.AppendLine($"- Resultado do mês: {Money(m.Net)}");
            if (m.ExpensesByCategory.Count > 0)
            {
                var top = m.ExpensesByCategory.OrderByDescending(kv => kv.Value).Take(MaxCategories)
                    .Select(kv => $"{kv.Key} {Money(kv.Value)}");
                sb.AppendLine($"- Despesas por categoria: {string.Join("; ", top)}");
            }
        }

        if (s.Budgets.Count > 0)
        {
            sb.AppendLine().AppendLine("## Orçamentos do mês");
            foreach (var b in s.Budgets)
                sb.AppendLine($"- {b.Category}: gasto {Money(b.Spent)} de {Money(b.Limit)} ({b.PercentUsed.ToString("0.#", culture)}% usado, restam {Money(b.Remaining)})");
        }

        if (s.Goals.Count > 0)
        {
            sb.AppendLine().AppendLine("## Metas");
            foreach (var g in s.Goals)
            {
                var deadline = g.Deadline is { } d ? $", prazo {d.ToString("MM/yyyy", culture)}" : "";
                sb.AppendLine($"- {g.Name}: {Money(g.CurrentAmount)} de {Money(g.TargetAmount)} ({g.PercentComplete.ToString("0.#", culture)}%{deadline})");
            }
        }

        if (s.Investments.Count > 0)
        {
            sb.AppendLine().AppendLine($"## Investimentos (total: {Money(s.Investments.Sum(i => i.CurrentValue))})");
            foreach (var i in s.Investments)
                sb.AppendLine($"- {i.Name} ({i.Type}): {Money(i.CurrentValue)}");
        }

        if (s.Debts.Count > 0)
        {
            sb.AppendLine().AppendLine("## Dívidas");
            foreach (var d in s.Debts)
                sb.AppendLine($"- {d.Name}: saldo devedor {Money(d.OutstandingBalance)}, juros {d.MonthlyInterestRate.ToString("0.##", culture)}% a.m., parcela {Money(d.MonthlyPayment)}");
        }

        if (s.Market is { } mk)
        {
            string Pct(decimal v) => v.ToString("0.##", culture) + "% a.a.";
            sb.AppendLine().AppendLine($"## Referências de mercado (em {mk.AsOf.ToString("dd/MM/yyyy", culture)})");
            sb.AppendLine($"- Selic: {Pct(mk.SelicAnnual)}; CDI: {Pct(mk.CdiAnnual)}; Poupança: {Pct(mk.SavingsAnnual)}; " +
                          $"Inflação (IPCA 12 meses): {mk.InflationIpca12Months.ToString("0.##", culture)}%");
        }

        if (s.RecentTransactions.Count > 0)
        {
            sb.AppendLine().AppendLine("## Últimas transações");
            foreach (var t in s.RecentTransactions.OrderByDescending(t => t.Date).Take(MaxTransactions))
                sb.AppendLine($"- {t.Date.ToString("dd/MM", culture)} {t.Description} ({t.Category}): {Money(t.Amount)}");
        }

        return sb.ToString().TrimEnd();
    }

    internal static string FormatMoney(decimal value, string currency, CultureInfo culture)
    {
        // Use the culture's currency format when it matches (BRL + pt-BR → "R$ 1.234,56"),
        // otherwise "1,234.56 USD" so the model never mislabels a foreign currency as reais.
        var regionCurrency = TryGetRegionCurrency(culture);
        var text = string.Equals(regionCurrency, currency, StringComparison.OrdinalIgnoreCase)
            ? value.ToString("C2", culture)
            : $"{value.ToString("N2", culture)} {currency}";
        return text.Replace(' ', ' '); // plain spaces: fewer odd tokens for the model
    }

    private static string? TryGetRegionCurrency(CultureInfo culture)
    {
        try { return new RegionInfo(culture.Name).ISOCurrencySymbol; }
        catch (ArgumentException) { return null; }
    }
}
