using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Shop.BuildingBlocks;

namespace Shop.Messaging.AzureServiceBus;

/// <summary>
/// Maps integration event CLR types to stable names carried in the message <c>Subject</c>, and back.
/// The name is the type name (for example <c>OrderPlaced</c>), so a namespace can change without breaking consumers.
/// </summary>
public sealed class IntegrationEventTypeRegistry
{
    private readonly Dictionary<string, Type> _byName = new(StringComparer.Ordinal);
    private readonly Dictionary<Type, string> _byType = [];

    public IntegrationEventTypeRegistry(IEnumerable<Type> eventTypes)
    {
        ArgumentNullException.ThrowIfNull(eventTypes);
        foreach (var type in eventTypes)
        {
            if (!IsIntegrationEvent(type))
            {
                throw new ArgumentException($"{type} is not a concrete {nameof(IIntegrationEvent)}.", nameof(eventTypes));
            }

            if (_byType.ContainsKey(type))
            {
                continue;
            }

            if (!_byName.TryAdd(type.Name, type))
            {
                throw new ArgumentException($"Two integration events are named {type.Name}: {_byName[type.Name]} and {type}.", nameof(eventTypes));
            }

            _byType[type] = type.Name;
        }
    }

    public IReadOnlyCollection<Type> EventTypes => _byType.Keys;

    /// <summary>Registers every concrete integration event declared in the given assemblies.</summary>
    public static IntegrationEventTypeRegistry FromAssemblies(params Assembly[] assemblies)
    {
        ArgumentNullException.ThrowIfNull(assemblies);
        return new IntegrationEventTypeRegistry(assemblies.SelectMany(a => a.GetTypes()).Where(IsIntegrationEvent));
    }

    public string GetName(Type eventType)
    {
        ArgumentNullException.ThrowIfNull(eventType);
        return _byType.TryGetValue(eventType, out var name)
            ? name
            : throw new InvalidOperationException($"Integration event {eventType} is not registered for Azure Service Bus.");
    }

    public bool TryGetType(string? name, [NotNullWhen(true)] out Type? eventType)
    {
        eventType = null;
        return name is not null && _byName.TryGetValue(name, out eventType);
    }

    private static bool IsIntegrationEvent(Type type) =>
        type is { IsClass: true, IsAbstract: false, IsGenericTypeDefinition: false } && typeof(IIntegrationEvent).IsAssignableFrom(type);
}
