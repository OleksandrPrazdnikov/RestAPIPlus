using System.Text.Json;

namespace Shop.BuildingBlocks.Outbox;

public enum OutboxMessageStatus
{
    /// <summary>Waiting to be published (first time or after a failed attempt).</summary>
    Pending,

    /// <summary>Published to the transport.</summary>
    Processed,

    /// <summary>Gave up: unknown event type or <see cref="OutboxOptions.MaxAttempts"/> reached. Needs a person.</summary>
    Poisoned,
}

/// <summary>
/// An integration event stored next to the module's data, in the same transaction as the state change
/// that produced it. The outbox dispatcher publishes it afterwards and marks it processed.
/// </summary>
public sealed record OutboxMessage(Guid EventId, string EventType, string Payload, DateTimeOffset OccurredAt, DateTimeOffset CreatedAt)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public OutboxMessageStatus Status { get; init; } = OutboxMessageStatus.Pending;

    public int Attempts { get; init; }

    /// <summary>When the dispatcher may try to publish the message (again).</summary>
    public DateTimeOffset NextAttemptAt { get; init; } = CreatedAt;

    public DateTimeOffset? ProcessedAt { get; init; }

    public string? LastError { get; init; }

    /// <summary>
    /// W3C <c>traceparent</c> of the span that raised the event (the HTTP request), captured when the message is created.
    /// Publishing continues that trace, also when the relay retries the message minutes later.
    /// </summary>
    public string? TraceParent { get; init; }

    /// <summary>W3C <c>tracestate</c> that goes with <see cref="TraceParent"/>.</summary>
    public string? TraceState { get; init; }

    public static OutboxMessage Create(IIntegrationEvent integrationEvent, IntegrationEventTypeRegistry registry, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(registry);
        var type = integrationEvent.GetType();
        var (traceParent, traceState) = MessagingDiagnostics.CaptureCurrent();
        return new OutboxMessage(
            integrationEvent.EventId,
            registry.GetName(type),
            JsonSerializer.Serialize(integrationEvent, type, JsonOptions),
            integrationEvent.OccurredAt,
            now)
        {
            TraceParent = traceParent,
            TraceState = traceState,
        };
    }

    /// <exception cref="InvalidOperationException">The event type is unknown or the payload is broken.</exception>
    public IIntegrationEvent ToEvent(IntegrationEventTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        if (!registry.TryGetType(EventType, out var type))
        {
            throw new InvalidOperationException($"Unknown integration event type '{EventType}'.");
        }

        try
        {
            return JsonSerializer.Deserialize(Payload, type, JsonOptions) as IIntegrationEvent
                ?? throw new InvalidOperationException($"Payload of {EventType} is empty.");
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"Payload is not a valid {EventType}: {ex.Message}", ex);
        }
    }
}
