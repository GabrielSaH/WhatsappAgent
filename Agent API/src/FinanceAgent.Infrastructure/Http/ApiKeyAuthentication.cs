using System.Net.Http.Headers;

namespace FinanceAgent.Infrastructure.Http;

/// <summary>Adds a configured API key to every request of an outgoing <see cref="HttpClient"/>.</summary>
internal static class ApiKeyAuthentication
{
    /// <summary>
    /// "Authorization" → <c>Authorization: Bearer &lt;key&gt;</c> (what the WhatsApp gateway expects);
    /// any other header name → <c>&lt;header&gt;: &lt;key&gt;</c>. No key → nothing is added.
    /// </summary>
    public static void Apply(HttpClient http, string header, string? apiKey)
    {
        if (string.IsNullOrEmpty(apiKey)) return;

        if (string.Equals(header, "Authorization", StringComparison.OrdinalIgnoreCase))
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        else
            http.DefaultRequestHeaders.Add(header, apiKey);
    }
}
