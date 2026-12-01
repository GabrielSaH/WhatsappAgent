using System.Globalization;
using FinanceAgent.Application.Agent.Prompting;
using FinanceAgent.Tests.Fakes;

namespace FinanceAgent.Tests.Application;

public class FinancialContextFormatterTests
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    [Fact]
    public void Formats_every_section_in_brazilian_reais()
    {
        var text = new FinancialContextFormatter().Format(TestData.Snapshot(), PtBr);

        Assert.Contains("STATUS: DISPONÍVEL", text);
        Assert.Contains("Conta corrente (corrente): R$ 1.234,56", text);
        Assert.Contains("Receitas: R$ 5.000,00", text);
        Assert.Contains("Resultado do mês: R$ 1.500,00", text);
        Assert.Contains("Alimentação: gasto R$ 900,00 de R$ 1.000,00 (90% usado, restam R$ 100,00)", text);
        Assert.Contains("Reserva: R$ 2.500,00 de R$ 10.000,00 (25%, prazo 12/2027)", text);
        Assert.Contains("juros 12,5% a.m.", text);
        Assert.Contains("20/11 Mercado (Alimentação): -R$ 150,75", text);
        Assert.Contains("Selic: 15% a.a.; CDI: 14,9% a.a.; Poupança: 8,3% a.a.; Inflação (IPCA 12 meses): 4,7%", text);
        Assert.Contains("atualizados em 24/11/2026.", text); // date only: keeps the prompt stable for the KV cache
        Assert.DoesNotContain(' ', text);
    }

    [Fact]
    public void Foreign_currency_is_labelled_with_its_code() =>
        Assert.Equal("1.000,00 USD", FinancialContextFormatter.FormatMoney(1000m, "USD", PtBr));

    [Fact]
    public void Caps_the_number_of_transactions()
    {
        var many = Enumerable.Range(1, 50)
            .Select(i => new FinanceAgent.Domain.Finance.Transaction(new DateOnly(2026, 11, 1).AddDays(i % 28), $"T{i}", "X", -1m))
            .ToArray();
        var snapshot = TestData.Snapshot() with { RecentTransactions = many };

        var text = new FinancialContextFormatter().Format(snapshot, PtBr);

        Assert.Equal(FinancialContextFormatter.MaxTransactions, text.Split('\n').Count(l => l.Contains("(X)")));
    }
}
