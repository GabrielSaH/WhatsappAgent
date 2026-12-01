using System.Net;
using System.Text;
using System.Text.Json;
using FinanceAgent.Domain.Finance;
using FinanceAgent.Infrastructure.FinancialData;
using FinanceAgent.Tests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace FinanceAgent.Tests.Infrastructure;

public class HttpFinancialDataProviderTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            return Task.FromResult(respond(request));
        }
    }

    private const string Phone = "5511999998888";

    private static (HttpFinancialDataProvider Provider, StubHandler Handler) Create(
        Func<HttpRequestMessage, HttpResponseMessage> respond, string? pathTemplate = null)
    {
        var handler = new StubHandler(respond);
        var http = new HttpClient(handler) { BaseAddress = new Uri("http://db.local") };
        var options = new FinancialDataOptions();
        if (pathTemplate is not null) options.SnapshotPathTemplate = pathTemplate;
        var provider = new HttpFinancialDataProvider(http, Options.Create(options), NullLogger<HttpFinancialDataProvider>.Instance);
        return (provider, handler);
    }

    [Fact]
    public async Task Ok_response_is_deserialized_from_the_documented_contract()
    {
        var json = JsonSerializer.Serialize(TestData.Snapshot(), HttpFinancialDataProvider.Json);
        var (provider, handler) = Create(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        });

        var result = await provider.GetSnapshotAsync(Phone, default);

        Assert.Equal(FinancialDataStatus.Available, result.Status);
        Assert.Equal(1234.56m, result.Snapshot!.Accounts[0].Balance);
        Assert.Equal(900m, result.Snapshot.CurrentMonth!.ExpensesByCategory["Alimentação"]);
        Assert.Equal(HttpMethod.Get, handler.LastRequest!.Method);
        Assert.Equal("/users/5511999998888/financial-snapshot", handler.LastRequest.RequestUri!.AbsolutePath);
    }

    [Theory]
    [InlineData("+55 (11) 99999-8888")]
    [InlineData("5511999998888@s.whatsapp.net")]
    [InlineData("5511999998888:3@s.whatsapp.net")]
    public async Task The_request_carries_only_the_phone_digits(string userId)
    {
        var (provider, handler) = Create(_ => new HttpResponseMessage(HttpStatusCode.NotFound));

        await provider.GetSnapshotAsync(userId, default);

        Assert.Equal("/users/5511999998888/financial-snapshot", handler.LastRequest!.RequestUri!.AbsolutePath);
    }

    [Theory]
    [InlineData("/financial-snapshot?phone={phone}", "/financial-snapshot?phone=5511999998888")]
    [InlineData("/users/{userId}/financial-snapshot", "/users/5511999998888/financial-snapshot")] // legacy placeholder
    public async Task Path_template_is_configurable(string template, string expected)
    {
        var (provider, handler) = Create(_ => new HttpResponseMessage(HttpStatusCode.NotFound), template);

        await provider.GetSnapshotAsync(Phone, default);

        Assert.Equal(expected, handler.LastRequest!.RequestUri!.PathAndQuery);
    }

    [Theory]
    [InlineData("80401955573785@lid")]
    [InlineData("reset-user")]
    public async Task Users_without_a_phone_number_are_never_sent_to_the_db(string userId)
    {
        var (provider, handler) = Create(_ => throw new InvalidOperationException("must not be called"));

        var result = await provider.GetSnapshotAsync(userId, default);

        Assert.Equal(FinancialDataStatus.UserNotFound, result.Status);
        Assert.Null(handler.LastRequest);
    }

    [Fact]
    public async Task Minimal_snapshot_with_omitted_lists_is_accepted_and_formattable()
    {
        const string json = """{ "userId": "u", "currency": "BRL", "asOf": "2026-11-24T10:00:00-03:00", "currentMonth": { "month": "2026-11-01", "income": 100, "expenses": 50 } }""";
        var (provider, _) = Create(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        });

        var result = await provider.GetSnapshotAsync(Phone, default);

        Assert.Equal(FinancialDataStatus.Available, result.Status);
        Assert.Empty(result.Snapshot!.Accounts);
        var text = new FinanceAgent.Application.Agent.Prompting.FinancialContextFormatter()
            .Format(result.Snapshot, System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));
        Assert.Contains("Receitas: R$ 100,00", text);
    }

    [Fact]
    public async Task Not_found_means_user_not_found() =>
        Assert.Equal(FinancialDataStatus.UserNotFound,
            (await Create(_ => new HttpResponseMessage(HttpStatusCode.NotFound)).Provider.GetSnapshotAsync(Phone, default)).Status);

    [Fact]
    public async Task Server_error_means_unreachable() =>
        Assert.Equal(FinancialDataStatus.Unreachable,
            (await Create(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)).Provider.GetSnapshotAsync(Phone, default)).Status);

    [Fact]
    public async Task Network_failure_means_unreachable_not_an_exception() =>
        Assert.Equal(FinancialDataStatus.Unreachable,
            (await Create(_ => throw new HttpRequestException("connection refused")).Provider.GetSnapshotAsync(Phone, default)).Status);

    [Fact]
    public async Task Invalid_json_means_unreachable() =>
        Assert.Equal(FinancialDataStatus.Unreachable,
            (await Create(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{oops", Encoding.UTF8, "application/json") })
                .Provider.GetSnapshotAsync(Phone, default)).Status);
}
