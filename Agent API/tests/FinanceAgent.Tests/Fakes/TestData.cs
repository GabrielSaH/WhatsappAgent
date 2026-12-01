using FinanceAgent.Application.Abstractions;
using FinanceAgent.Application.Agent;
using FinanceAgent.Domain.Finance;
using Microsoft.Extensions.Options;

namespace FinanceAgent.Tests.Fakes;

internal static class TestData
{
    public static readonly DateTimeOffset Now = new(2026, 11, 24, 15, 0, 0, TimeSpan.Zero);

    public static IOptions<AgentOptions> AgentOptions(Action<AgentOptions>? configure = null)
    {
        var o = new AgentOptions();
        configure?.Invoke(o);
        return Options.Create(o);
    }

    public static FinancialSnapshot Snapshot() => new(
        "u1", "BRL", Now,
        [new AccountBalance("Conta corrente", "corrente", 1234.56m)],
        new MonthlySummary(new DateOnly(2026, 11, 1), 5000m, 3500m, new Dictionary<string, decimal> { ["Alimentação"] = 900m }),
        [new Budget("Alimentação", 1000m, 900m)],
        [new FinancialGoal("Reserva", 10000m, 2500m, new DateOnly(2027, 12, 1))],
        [new Investment("Tesouro Selic", "Tesouro Direto", 2000m)],
        [new Debt("Cartão", 1500m, 12.5m, 300m)],
        [new Transaction(new DateOnly(2026, 11, 20), "Mercado", "Alimentação", -150.75m)],
        new MarketReference(15m, 14.9m, 8.3m, 4.7m, new DateOnly(2026, 11, 24)));
}

internal sealed class StaticPromptSource : IPromptTemplateSource
{
    public PromptTemplates Get() => new("Você é {{BOT_NAME}}. Hoje é {{TODAY}}.", "# DADOS FINANCEIROS DO USUÁRIO\nSTATUS: SEM ACESSO.");
}

internal sealed class FixedDataProvider(FinancialDataResult result) : IFinancialDataProvider
{
    public Task<FinancialDataResult> GetSnapshotAsync(string userId, CancellationToken cancellationToken) => Task.FromResult(result);
}

internal sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;
    public override DateTimeOffset GetUtcNow() => Now;
}
