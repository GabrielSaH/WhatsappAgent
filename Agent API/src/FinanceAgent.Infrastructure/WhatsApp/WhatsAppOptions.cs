using System.ComponentModel.DataAnnotations;

namespace FinanceAgent.Infrastructure.WhatsApp;

public enum WhatsAppGatewayMode
{
    /// <summary>POST replies to the existing WhatsApp bot API (production).</summary>
    Http,

    /// <summary>Keep replies in memory and log them; inspect with GET /api/dev/outbox (development / demos).</summary>
    DevOutbox,
}

/// <summary>How to reach the existing WhatsApp bot API. Bound from the "WhatsApp" section.</summary>
public sealed class WhatsAppOptions
{
    public const string SectionName = "WhatsApp";

    public WhatsAppGatewayMode Mode { get; set; } = WhatsAppGatewayMode.Http;

    /// <summary>Base URL of the bot API, e.g. http://localhost:3000.</summary>
    [Url]
    public string BaseUrl { get; set; } = "http://localhost:3000";

    /// <summary>Endpoint that sends a WhatsApp message (relative to <see cref="BaseUrl"/>).</summary>
    [Required]
    public string SendMessagePath { get; set; } = "/api/messages/send";

    /// <summary>Secret sent to the bot API: the gateway's BOT_API_KEY.</summary>
    public string? ApiKey { get; set; }

    /// <summary>
    /// Header that carries <see cref="ApiKey"/>. "Authorization" (default, what the Baileys gateway expects) sends
    /// "Authorization: Bearer &lt;key&gt;"; any other name sends the key as-is in that header.
    /// </summary>
    [Required]
    public string ApiKeyHeader { get; set; } = "Authorization";

    [Range(1, 120)]
    public int TimeoutSeconds { get; set; } = 15;
}
