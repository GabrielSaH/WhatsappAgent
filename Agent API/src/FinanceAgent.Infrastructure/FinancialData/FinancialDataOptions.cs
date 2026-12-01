using System.ComponentModel.DataAnnotations;

namespace FinanceAgent.Infrastructure.FinancialData;

public enum FinancialDataMode
{
    /// <summary>No DB API exists yet: every lookup returns NotConfigured (current project state).</summary>
    None,

    /// <summary>Fake, fixed data for every user — demonstrates the "with data" behaviour without a DB.</summary>
    Sample,

    /// <summary>Call the real financial DB API over HTTP.</summary>
    Http,
}

/// <summary>Bound from the "FinancialData" configuration section.</summary>
public sealed class FinancialDataOptions
{
    public const string SectionName = "FinancialData";

    public FinancialDataMode Mode { get; set; } = FinancialDataMode.None;

    /// <summary>Base URL of the DB API (Http mode).</summary>
    [Url]
    public string? BaseUrl { get; set; }

    /// <summary>
    /// Snapshot endpoint, relative to <see cref="BaseUrl"/>. "{phone}" is replaced by the user's phone number
    /// (digits with country code, e.g. 5547999999999). A query string works too: "/financial-snapshot?phone={phone}".
    /// </summary>
    [Required]
    public string SnapshotPathTemplate { get; set; } = "/users/{phone}/financial-snapshot";

    public string? ApiKey { get; set; }

    /// <summary>Header that carries <see cref="ApiKey"/>. "Authorization" sends it as "Authorization: Bearer &lt;key&gt;".</summary>
    [Required]
    public string ApiKeyHeader { get; set; } = "X-Api-Key";

    /// <summary>
    /// Per-attempt timeout. Kept short: if the DB is slow the agent should still answer (without data)
    /// rather than leave the user waiting.
    /// </summary>
    [Range(1, 60)]
    public int TimeoutSeconds { get; set; } = 4;

    /// <summary>Cache successful snapshots for this long (0 = no cache). Avoids one DB call per message in a chat burst.</summary>
    [Range(0, 3600)]
    public int CacheSeconds { get; set; } = 60;
}
