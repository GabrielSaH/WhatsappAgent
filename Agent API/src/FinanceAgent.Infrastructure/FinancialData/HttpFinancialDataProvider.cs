using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FinanceAgent.Application.Abstractions;
using FinanceAgent.Domain.Finance;
using FinanceAgent.Domain.Messaging;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FinanceAgent.Infrastructure.FinancialData;

/// <summary>
/// Client for the (future) financial DB API.  GET {BaseUrl}/users/{phone}/financial-snapshot → <see cref="FinancialSnapshot"/> JSON.
/// The request identifies the user by phone number ONLY (digits, with country code). Senders without a known phone
/// number (e.g. WhatsApp LIDs) are never sent to the DB API.
/// Translates every failure into a <see cref="FinancialDataResult"/> status so the agent can still answer.
/// </summary>
internal sealed partial class HttpFinancialDataProvider(
    HttpClient http,
    IOptions<FinancialDataOptions> options,
    ILogger<HttpFinancialDataProvider> logger) : IFinancialDataProvider
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<FinancialDataResult> GetSnapshotAsync(string userId, CancellationToken cancellationToken)
    {
        var phone = PhoneNumber.TryNormalize(userId);
        if (phone is null)
        {
            LogNoPhone(userId);
            return FinancialDataResult.UserNotFound("Sender has no known phone number; the DB API is only queried by phone.");
        }

        var path = BuildPath(options.Value.SnapshotPathTemplate, phone);
        try
        {
            using var response = await http.GetAsync(path, cancellationToken);

            if (response.StatusCode == HttpStatusCode.NotFound)
                return FinancialDataResult.UserNotFound();

            if (!response.IsSuccessStatusCode)
                return Unreachable($"DB API returned HTTP {(int)response.StatusCode}");

            var snapshot = await response.Content.ReadFromJsonAsync<FinancialSnapshot>(Json, cancellationToken);
            return snapshot is null
                ? Unreachable("DB API returned an empty body")
                : FinancialDataResult.Available(Normalize(snapshot));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException
                                       or Polly.Timeout.TimeoutRejectedException or Polly.CircuitBreaker.BrokenCircuitException)
        {
            return Unreachable($"{ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>Fills "{phone}" (or the legacy "{userId}") in the configured path, e.g. "/users/{phone}/financial-snapshot".</summary>
    internal static string BuildPath(string template, string phone)
    {
        var escaped = Uri.EscapeDataString(phone);
        return template
            .Replace("{phone}", escaped, StringComparison.Ordinal)
            .Replace("{userId}", escaped, StringComparison.Ordinal);
    }

    /// <summary>JSON may omit lists; System.Text.Json then leaves them null. Replace with empty lists.</summary>
    internal static FinancialSnapshot Normalize(FinancialSnapshot s) => s with
    {
        Accounts = s.Accounts ?? [],
        Budgets = s.Budgets ?? [],
        Goals = s.Goals ?? [],
        Investments = s.Investments ?? [],
        Debts = s.Debts ?? [],
        RecentTransactions = s.RecentTransactions ?? [],
        CurrentMonth = s.CurrentMonth is { ExpensesByCategory: null } m
            ? m with { ExpensesByCategory = new Dictionary<string, decimal>() }
            : s.CurrentMonth,
    };

    private FinancialDataResult Unreachable(string detail)
    {
        LogUnreachable(detail);
        return FinancialDataResult.Unreachable(detail);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Financial DB API unavailable, answering without data: {Detail}")]
    private partial void LogUnreachable(string detail);

    [LoggerMessage(Level = LogLevel.Information, Message = "User {UserId} has no known phone number; not querying the financial DB API")]
    private partial void LogNoPhone(string userId);
}
