using FinanceAgent.Infrastructure.WhatsApp;

namespace FinanceAgent.Api.Endpoints;

/// <summary>Development helpers. Only mapped when WhatsApp:Mode is DevOutbox.</summary>
public static class DevEndpoints
{
    public static IEndpointRouteBuilder MapDevEndpoints(this IEndpointRouteBuilder app)
    {
        if (app.ServiceProvider.GetService<DevOutboxWhatsAppGateway>() is null)
            return app;

        app.MapGet("/api/dev/outbox", (DevOutboxWhatsAppGateway outbox) => TypedResults.Ok(outbox.Sent.Reverse()))
            .WithTags("Development")
            .WithSummary("Replies the agent 'sent' to WhatsApp (newest first) — DevOutbox mode only");

        return app;
    }
}
