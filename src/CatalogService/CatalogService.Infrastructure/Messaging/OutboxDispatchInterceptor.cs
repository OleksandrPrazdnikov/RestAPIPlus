using CatalogService.Infrastructure.Persistence;
using CatalogService.Infrastructure.Persistence.Outbox;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Shop.BuildingBlocks.Outbox;

namespace CatalogService.Infrastructure.Messaging;

/// <summary>
/// Publishes the outbox right after a save that wrote new events, so the cart learns about a change without
/// waiting for the relay. Failures are only logged: the rows are committed and the background relay retries them.
/// </summary>
internal sealed class OutboxDispatchInterceptor(OutboxDispatcher dispatcher, CatalogOutboxStore store) : SaveChangesInterceptor
{
    public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.Context is CatalogDbContext { HasNewOutboxMessages: true } context)
        {
            context.HasNewOutboxMessages = false;
            await dispatcher.TryDispatchAsync(store, cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.Context is CatalogDbContext context)
        {
            context.HasNewOutboxMessages = false;
        }
    }

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        SaveChangesFailed(eventData);
        return Task.CompletedTask;
    }
}
