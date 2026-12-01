using System.ComponentModel.DataAnnotations;

namespace FinanceAgent.Infrastructure.Messaging;

/// <summary>Bound from the "Queue" section.</summary>
public sealed class QueueOptions
{
    public const string SectionName = "Queue";

    /// <summary>
    /// Max messages waiting for the LLM. At ~20–40 s per reply on a laptop CPU, 50 queued messages is already
    /// a ~25 min backlog; beyond that it is better to reject (503) than to answer an hour late.
    /// </summary>
    [Range(1, 10000)]
    public int Capacity { get; set; } = 50;

    /// <summary>How long a message id is remembered for duplicate detection.</summary>
    [Range(1, 1440)]
    public int DeduplicationWindowMinutes { get; set; } = 60;
}
