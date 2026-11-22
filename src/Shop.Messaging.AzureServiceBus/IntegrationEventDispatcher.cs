using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Shop.BuildingBlocks;

namespace Shop.Messaging.AzureServiceBus;

/// <summary>
/// Delivers an event received from the broker to every <see cref="IIntegrationEventConsumer{TEvent}"/>
/// registered by the modules, in a fresh DI scope per message (like one HTTP request).
/// </summary>
public sealed class IntegrationEventDispatcher(IServiceScopeFactory scopeFactory)
{
    private static readonly MethodInfo DispatchCoreMethod =
        typeof(IntegrationEventDispatcher).GetMethod(nameof(DispatchCoreAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly ConcurrentDictionary<Type, Func<IServiceProvider, IIntegrationEvent, CancellationToken, Task<int>>> Dispatchers = new();

    /// <returns>Number of consumers that handled the event.</returns>
    public async Task<int> DispatchAsync(IIntegrationEvent integrationEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        var dispatch = Dispatchers.GetOrAdd(integrationEvent.GetType(), static type =>
            DispatchCoreMethod.MakeGenericMethod(type).CreateDelegate<Func<IServiceProvider, IIntegrationEvent, CancellationToken, Task<int>>>());

        var scope = scopeFactory.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            return await dispatch(scope.ServiceProvider, integrationEvent, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<int> DispatchCoreAsync<TEvent>(IServiceProvider services, IIntegrationEvent integrationEvent, CancellationToken cancellationToken)
        where TEvent : IIntegrationEvent
    {
        var handled = 0;
        foreach (var consumer in services.GetServices<IIntegrationEventConsumer<TEvent>>())
        {
            await consumer.HandleAsync((TEvent)integrationEvent, cancellationToken).ConfigureAwait(false);
            handled++;
        }

        return handled;
    }
}
