using Shop.BuildingBlocks;
using Shop.Contracts;

namespace Shop.Messaging.Tests;

/// <summary>Remembers every event it got; optionally fails, like a handler with a transient error.</summary>
internal sealed class RecordingConsumer : IIntegrationEventConsumer<OrderPlaced>, IIntegrationEventConsumer<OrderCancelled>
{
    public List<IIntegrationEvent> Received { get; } = [];

    public Exception? FailWith { get; set; }

    public Task HandleAsync(OrderPlaced integrationEvent, CancellationToken cancellationToken) => Record(integrationEvent);

    public Task HandleAsync(OrderCancelled integrationEvent, CancellationToken cancellationToken) => Record(integrationEvent);

    private Task Record(IIntegrationEvent integrationEvent)
    {
        if (FailWith is not null)
        {
            throw FailWith;
        }

        Received.Add(integrationEvent);
        return Task.CompletedTask;
    }
}

internal sealed class SecondOrderPlacedConsumer : IIntegrationEventConsumer<OrderPlaced>
{
    public int Calls { get; private set; }

    public Task HandleAsync(OrderPlaced integrationEvent, CancellationToken cancellationToken)
    {
        Calls++;
        return Task.CompletedTask;
    }
}
