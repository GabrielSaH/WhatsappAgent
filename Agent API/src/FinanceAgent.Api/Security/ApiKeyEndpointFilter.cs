using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace FinanceAgent.Api.Security;

/// <summary>
/// Rejects requests whose API key does not match ApiSecurity:InboundApiKey. The key is read from the
/// X-Api-Key header or, if that is absent, from "Authorization: Bearer &lt;key&gt;" (what the WhatsApp gateway sends).
/// </summary>
internal sealed class ApiKeyEndpointFilter(IOptions<ApiSecurityOptions> options) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var expected = options.Value.InboundApiKey;
        if (string.IsNullOrEmpty(expected))
            return await next(context);

        var provided = ReadProvidedKey(context.HttpContext.Request);

        // Constant-time comparison: response time must not reveal how many characters matched.
        var ok = CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(provided), Encoding.UTF8.GetBytes(expected));
        return ok ? await next(context) : TypedResults.Unauthorized();
    }

    internal static string ReadProvidedKey(HttpRequest request)
    {
        var apiKey = request.Headers[ApiSecurityOptions.HeaderName].ToString();
        if (apiKey.Length > 0) return apiKey;

        const string bearer = "Bearer ";
        var authorization = request.Headers.Authorization.ToString();
        return authorization.StartsWith(bearer, StringComparison.OrdinalIgnoreCase)
            ? authorization[bearer.Length..].Trim()
            : string.Empty;
    }
}
