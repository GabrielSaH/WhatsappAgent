namespace FinanceAgent.Application.Abstractions;

/// <summary>
/// Webhooks are "at least once": the bot may deliver the same message twice (retries, reconnects).
/// This remembers recently seen message ids so each message is answered only once.
/// </summary>
public interface IMessageDeduplicator
{
    /// <summary>True the first time an id is seen; false for repeats inside the retention window.</summary>
    bool TryRegister(string messageId);
}
