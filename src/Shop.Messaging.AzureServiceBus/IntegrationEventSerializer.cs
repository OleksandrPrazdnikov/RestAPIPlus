using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using Azure.Messaging.ServiceBus;
using Shop.BuildingBlocks;

namespace Shop.Messaging.AzureServiceBus;

/// <summary>
/// Turns integration events into Service Bus messages and back.
/// The body is JSON, <c>Subject</c> holds the event name and <c>MessageId</c> is the event id, so the broker's
/// duplicate detection drops a message that was sent twice after a retry.
/// </summary>
public sealed class IntegrationEventSerializer(IntegrationEventTypeRegistry registry)
{
    public const string EventTypeProperty = "EventType";
    public const string OccurredAtProperty = "OccurredAt";
    public const string JsonContentType = "application/json";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public ServiceBusMessage Serialize(IIntegrationEvent integrationEvent)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        var eventType = integrationEvent.GetType();
        var name = registry.GetName(eventType);

        var message = new ServiceBusMessage(JsonSerializer.SerializeToUtf8Bytes(integrationEvent, eventType, JsonOptions))
        {
            MessageId = integrationEvent.EventId.ToString(),
            Subject = name,
            ContentType = JsonContentType,
        };
        message.ApplicationProperties[EventTypeProperty] = name;
        message.ApplicationProperties[OccurredAtProperty] = integrationEvent.OccurredAt.ToString("O", CultureInfo.InvariantCulture);
        return message;
    }

    /// <summary>
    /// Reads the event from a received message. Returns false with a reason when the event type is unknown
    /// or the body is not valid JSON for that type: such a message can never succeed and goes to the dead-letter queue.
    /// </summary>
    public bool TryDeserialize(
        ServiceBusReceivedMessage message,
        [NotNullWhen(true)] out IIntegrationEvent? integrationEvent,
        [NotNullWhen(false)] out string? error)
    {
        ArgumentNullException.ThrowIfNull(message);
        integrationEvent = null;

        var name = message.Subject;
        if (string.IsNullOrEmpty(name) && message.ApplicationProperties.TryGetValue(EventTypeProperty, out var property))
        {
            name = property as string;
        }

        if (!registry.TryGetType(name, out var eventType))
        {
            error = $"Unknown integration event type '{name}'.";
            return false;
        }

        try
        {
            integrationEvent = JsonSerializer.Deserialize(message.Body.ToMemory().Span, eventType, JsonOptions) as IIntegrationEvent;
        }
        catch (JsonException ex)
        {
            error = $"Body is not a valid {name}: {ex.Message}";
            return false;
        }

        if (integrationEvent is null)
        {
            error = $"Body of {name} is empty.";
            return false;
        }

        error = null;
        return true;
    }
}
