using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Shop.BuildingBlocks;

/// <summary>Event that crosses a module boundary. Modules never share tables, only events and contracts.</summary>
public interface IIntegrationEvent
{
    Guid EventId { get; }

    DateTimeOffset OccurredAt { get; }
}

public abstract record IntegrationEvent : IIntegrationEvent
{
    public Guid EventId { get; init; } = Guid.NewGuid();

    public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow;
}

public interface IIntegrationEventConsumer<in TEvent>
    where TEvent : IIntegrationEvent
{
    Task HandleAsync(TEvent integrationEvent, CancellationToken cancellationToken);
}

public interface IEventBus
{
    Task PublishAsync<TEvent>(TEvent integrationEvent, CancellationToken cancellationToken = default)
        where TEvent : IIntegrationEvent;
}

public static class EventBusExtensions
{
    private static readonly MethodInfo PublishTypedMethod =
        typeof(EventBusExtensions).GetMethod(nameof(PublishTypedAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly ConcurrentDictionary<Type, Func<IEventBus, IIntegrationEvent, CancellationToken, Task>> Publishers = new();

    /// <summary>
    /// Publishes an event whose type is known only at run time (for example one read from the outbox),
    /// as if <c>PublishAsync&lt;TEvent&gt;</c> had been called with its concrete type.
    /// </summary>
    public static Task PublishAsRuntimeTypeAsync(this IEventBus bus, IIntegrationEvent integrationEvent, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(integrationEvent);
        var publish = Publishers.GetOrAdd(integrationEvent.GetType(), static type =>
            PublishTypedMethod.MakeGenericMethod(type).CreateDelegate<Func<IEventBus, IIntegrationEvent, CancellationToken, Task>>());
        return publish(bus, integrationEvent, cancellationToken);
    }

    private static Task PublishTypedAsync<TEvent>(IEventBus bus, IIntegrationEvent integrationEvent, CancellationToken cancellationToken)
        where TEvent : IIntegrationEvent =>
        bus.PublishAsync((TEvent)integrationEvent, cancellationToken);
}

/// <summary>
/// In-process bus: dispatches events synchronously to every registered handler.
/// When a module is extracted into a separate service this is replaced by a broker
/// (RabbitMQ / Azure Service Bus) behind the same interface, plus a transactional outbox.
/// </summary>
internal sealed partial class InProcessEventBus(IServiceProvider serviceProvider, ILogger<InProcessEventBus> logger) : IEventBus
{
    public async Task PublishAsync<TEvent>(TEvent integrationEvent, CancellationToken cancellationToken = default)
        where TEvent : IIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        LogPublishing(logger, typeof(TEvent).Name, integrationEvent.EventId);

        foreach (var handler in serviceProvider.GetServices<IIntegrationEventConsumer<TEvent>>())
        {
            await handler.HandleAsync(integrationEvent, cancellationToken).ConfigureAwait(false);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Publishing {EventType} {EventId}")]
    private static partial void LogPublishing(ILogger logger, string eventType, Guid eventId);
}
