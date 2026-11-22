namespace Shop.BuildingBlocks.Outbox;

/// <summary>
/// Outbox table of one module. Messages are added by the module's own store inside its transaction;
/// this interface is what the dispatcher needs to publish them and record the result.
/// </summary>
public interface IOutboxStore
{
    /// <summary>Module name, for logs.</summary>
    string Name { get; }

    /// <summary>
    /// Pending messages, oldest first, including those waiting for a retry: the dispatcher stops at the first
    /// one that is not due yet, so a newer event never overtakes an older one.
    /// </summary>
    IReadOnlyList<OutboxMessage> GetPending(int maxCount);

    OutboxMessage? Find(Guid eventId);

    void MarkProcessed(Guid eventId, DateTimeOffset processedAt);

    void MarkFailed(Guid eventId, int attempts, string lastError, DateTimeOffset nextAttemptAt, bool poisoned);

    /// <returns>Number of deleted messages.</returns>
    int DeleteProcessedBefore(DateTimeOffset cutoff);
}
