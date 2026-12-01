namespace FinanceAgent.Api.Security;

/// <summary>Bound from "ApiSecurity".</summary>
public sealed class ApiSecurityOptions
{
    public const string SectionName = "ApiSecurity";
    public const string HeaderName = "X-Api-Key";

    /// <summary>
    /// Shared secret callers must send, either in the X-Api-Key header or as "Authorization: Bearer &lt;key&gt;"
    /// (the WhatsApp gateway uses the latter, with its AI_API_KEY). Empty = no authentication
    /// (acceptable only on localhost during development). Prefer setting it via an environment variable:
    /// ApiSecurity__InboundApiKey=...
    /// </summary>
    public string? InboundApiKey { get; set; }
}
