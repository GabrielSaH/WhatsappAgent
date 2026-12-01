// =================================================================================================
//  FinanceAgent.Api — composition root.
//
//  WhatsApp bot ──POST /api/whatsapp/messages──▶ [queue] ──▶ MessageProcessingWorker ──▶ TreasurerAgent
//        ▲                                                                                │
//        └──────────────── POST {WhatsApp:BaseUrl}{SendMessagePath} ◀── IWhatsAppGateway ◀─┘
// =================================================================================================
using System.Text.Json;
using FinanceAgent.Api.Endpoints;
using FinanceAgent.Api.Health;
using FinanceAgent.Api.Security;
using FinanceAgent.Api.Workers;
using FinanceAgent.Application;
using FinanceAgent.Infrastructure;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

// 1. The layers (each one registers its own services and options).
builder.Services.AddFinanceAgentApplication();
builder.Services.AddFinanceAgentInfrastructure(builder.Configuration);

// 2. Host-level services.
builder.Services.AddOptions<ApiSecurityOptions>().BindConfiguration(ApiSecurityOptions.SectionName);
builder.Services.AddHostedService<MessageProcessingWorker>();
builder.Services.AddValidation();        // DataAnnotations on request records → automatic 400 ValidationProblem
builder.Services.AddProblemDetails();    // RFC 9457 error bodies
builder.Services.AddOpenApi();           // /openapi/v1.json
builder.Services.AddHealthChecks().AddCheck<LocalModelHealthCheck>("local-llm");

var app = builder.Build();

// 3. HTTP pipeline.
app.UseExceptionHandler();
app.UseStatusCodePages();
if (app.Environment.IsDevelopment())
    app.MapOpenApi();

app.MapHealthChecks("/health", new HealthCheckOptions { ResponseWriter = WriteHealthJson });
app.MapWhatsAppWebhook();
app.MapAgentEndpoints();
app.MapDevEndpoints();
app.MapGet("/", () => Results.Redirect("/health")).ExcludeFromDescription();

if (string.IsNullOrEmpty(app.Services.GetRequiredService<IOptions<ApiSecurityOptions>>().Value.InboundApiKey))
    app.Logger.LogWarning("ApiSecurity:InboundApiKey is empty: the webhook accepts unauthenticated requests. Set it outside development.");

app.Run();

static Task WriteHealthJson(HttpContext context, Microsoft.Extensions.Diagnostics.HealthChecks.HealthReport report)
{
    context.Response.ContentType = "application/json";
    return context.Response.WriteAsync(JsonSerializer.Serialize(new
    {
        status = report.Status.ToString(),
        checks = report.Entries.ToDictionary(e => e.Key, e => new
        {
            status = e.Value.Status.ToString(),
            description = e.Value.Description,
            data = e.Value.Data,
        }),
    }, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }));
}

/// <summary>Exposed so integration tests can boot the app with WebApplicationFactory.</summary>
public partial class Program;
