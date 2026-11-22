using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shop.BuildingBlocks.Outbox;

namespace CatalogService.Infrastructure.Persistence.Outbox;

/// <summary>
/// The catalog outbox in SQL Server, as the shared <see cref="OutboxDispatcher"/> sees it. Rows are added by
/// <see cref="CatalogDbContext"/> in the transaction that saves the product; this store only reads and updates them.
/// It is a singleton used by the background relay, so every call opens its own short-lived context.
/// </summary>
internal sealed class CatalogOutboxStore(IServiceScopeFactory scopeFactory) : IOutboxStore
{
    private const string Pending = nameof(OutboxMessageStatus.Pending);
    private const string Processed = nameof(OutboxMessageStatus.Processed);
    private const string Poisoned = nameof(OutboxMessageStatus.Poisoned);

    public string Name => "Catalog";

    public IReadOnlyList<OutboxMessage> GetPending(int maxCount) =>
        Use(db => db.OutboxMessages.AsNoTracking()
            .Where(m => m.Status == Pending)
            .OrderBy(m => m.Id)
            .Take(maxCount)
            .AsEnumerable()
            .Select(m => m.ToMessage())
            .ToList());

    public OutboxMessage? Find(Guid eventId) =>
        Use(db => db.OutboxMessages.AsNoTracking().FirstOrDefault(m => m.EventId == eventId)?.ToMessage());

    public void MarkProcessed(Guid eventId, DateTimeOffset processedAt) =>
        Update(eventId, db => db.OutboxMessages.Where(m => m.EventId == eventId).ExecuteUpdate(set => set
            .SetProperty(m => m.Status, Processed)
            .SetProperty(m => m.ProcessedAt, processedAt)));

    public void MarkFailed(Guid eventId, int attempts, string lastError, DateTimeOffset nextAttemptAt, bool poisoned)
    {
        ArgumentNullException.ThrowIfNull(lastError);
        var status = poisoned ? Poisoned : Pending;
        var error = lastError.Length > OutboxRecord.LastErrorMaxLength ? lastError[..OutboxRecord.LastErrorMaxLength] : lastError;
        Update(eventId, db => db.OutboxMessages.Where(m => m.EventId == eventId).ExecuteUpdate(set => set
            .SetProperty(m => m.Status, status)
            .SetProperty(m => m.Attempts, attempts)
            .SetProperty(m => m.LastError, error)
            .SetProperty(m => m.NextAttemptAt, nextAttemptAt)));
    }

    public int DeleteProcessedBefore(DateTimeOffset cutoff) =>
        Use(db => db.OutboxMessages
            .Where(m => m.Status == Processed && m.ProcessedAt < cutoff)
            .ExecuteDelete());

    private void Update(Guid eventId, Func<CatalogDbContext, int> update)
    {
        if (Use(update) == 0)
        {
            throw new InvalidOperationException($"Outbox message {eventId} not found in {Name}.");
        }
    }

    private T Use<T>(Func<CatalogDbContext, T> action)
    {
        using var scope = scopeFactory.CreateScope();
        return action(scope.ServiceProvider.GetRequiredService<CatalogDbContext>());
    }
}
