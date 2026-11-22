using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Logging;
using Shop.BuildingBlocks;

namespace Shop.Messaging.AzureServiceBus;

/// <summary>
/// Publisher: sends every integration event to the Service Bus topic. Modules keep depending only on
/// <see cref="IEventBus"/>, so switching between the in-process bus and the broker is a configuration change.
/// </summary>
internal sealed partial class AzureServiceBusEventBus(ServiceBusSender sender, IntegrationEventSerializer serializer, ILogger<AzureServiceBusEventBus> logger) : IEventBus
{
    public async Task PublishAsync<TEvent>(TEvent integrationEvent, CancellationToken cancellationToken = default)
        where TEvent : IIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        var message = serializer.Serialize(integrationEvent);
        await sender.SendMessageAsync(message, cancellationToken).ConfigureAwait(false);
        LogPublished(logger, message.Subject, integrationEvent.EventId, sender.EntityPath);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Published {EventType} {EventId} to Service Bus topic {Topic}")]
    private static partial void LogPublished(ILogger logger, string eventType, Guid eventId, string topic);
}
