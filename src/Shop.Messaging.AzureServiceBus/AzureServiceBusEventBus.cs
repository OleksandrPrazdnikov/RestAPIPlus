using System.Diagnostics;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Logging;
using Shop.BuildingBlocks;

namespace Shop.Messaging.AzureServiceBus;

/// <summary>
/// Publisher: sends every integration event to the Service Bus topic. Modules keep depending only on
/// <see cref="IEventBus"/>, so switching between the in-process bus and the broker is a configuration change.
/// Every message carries the W3C trace context of the publish span (<c>traceparent</c> and <c>Diagnostic-Id</c> in its
/// application properties) and the trace id as <c>CorrelationId</c>, so the consumer continues the same trace.
/// </summary>
internal sealed partial class AzureServiceBusEventBus(ServiceBusSender sender, IntegrationEventSerializer serializer, ILogger<AzureServiceBusEventBus> logger) : IEventBus
{
    public async Task PublishAsync<TEvent>(TEvent integrationEvent, CancellationToken cancellationToken = default)
        where TEvent : IIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        var message = serializer.Serialize(integrationEvent);

        // OpenTelemetry messaging conventions: "{destination} publish", kind Producer. In Application Insights it is a
        // dependency of the request; the consumer's span becomes its child.
        using var activity = MessagingDiagnostics.ActivitySource.StartActivity($"{sender.EntityPath} publish", ActivityKind.Producer);
        activity?.SetTag("messaging.system", "servicebus");
        activity?.SetTag("messaging.operation.type", "publish");
        activity?.SetTag("messaging.destination.name", sender.EntityPath);
        activity?.SetTag("messaging.message.id", message.MessageId);
        activity?.SetTag("shop.event.type", message.Subject);

        var current = Activity.Current;
        MessagingDiagnostics.Inject(current, message.ApplicationProperties);
        if (string.IsNullOrEmpty(message.CorrelationId) && current is not null)
        {
            message.CorrelationId = current.TraceId.ToHexString();
        }

        try
        {
            await sender.SendMessageAsync(message, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            throw;
        }

        LogPublished(logger, message.Subject, integrationEvent.EventId, sender.EntityPath, message.MessageId, message.CorrelationId);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Published {EventType} {EventId} to Service Bus topic {Topic} (message {MessageId}, correlation {CorrelationId})")]
    private static partial void LogPublished(ILogger logger, string eventType, Guid eventId, string topic, string messageId, string? correlationId);
}
