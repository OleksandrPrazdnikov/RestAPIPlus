using System.Collections.Concurrent;
using CatalogService.Contracts;
using Shop.BuildingBlocks;

namespace CatalogService.IntegrationTests.Messaging;

/// <summary>Stands in for the broker: records what is published, or fails like an unreachable Service Bus.</summary>
public sealed class RecordingEventBus : IEventBus
{
    private readonly ConcurrentQueue<IIntegrationEvent> _published = new();

    /// <summary>When set, every publish throws it, as if the broker were down.</summary>
    public Exception? FailWith { get; set; }

    public IReadOnlyList<ProductUpdated> ProductUpdates(int productId) =>
        [.. _published.OfType<ProductUpdated>().Where(e => e.ProductId == productId)];

    public Task PublishAsync<TEvent>(TEvent integrationEvent, CancellationToken cancellationToken = default)
        where TEvent : IIntegrationEvent
    {
        if (FailWith is { } failure)
        {
            throw failure;
        }

        _published.Enqueue(integrationEvent);
        return Task.CompletedTask;
    }
}
