using Shop.BuildingBlocks.Outbox;

namespace CatalogService.Infrastructure.Persistence.Outbox;

/// <summary>
/// Row of the <c>OutboxMessages</c> table: an integration event saved in the same transaction as the product change
/// that produced it. <see cref="Id"/> is an identity, so rows are published in the order they were written.
/// </summary>
public sealed class OutboxRecord
{
    public const int EventTypeMaxLength = 200;
    public const int StatusMaxLength = 20;
    public const int LastErrorMaxLength = 2000;

    /// <summary><c>00-</c> + 32 + <c>-</c> + 16 + <c>-</c> + 2 characters.</summary>
    public const int TraceParentMaxLength = 55;

    /// <summary>W3C allows 32 list members of up to 256 characters; 512 is plenty for the vendors in use.</summary>
    public const int TraceStateMaxLength = 512;

    public long Id { get; set; }

    public Guid EventId { get; set; }

    public string EventType { get; set; } = string.Empty;

    public string Payload { get; set; } = string.Empty;

    public DateTimeOffset OccurredAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string Status { get; set; } = nameof(OutboxMessageStatus.Pending);

    public int Attempts { get; set; }

    public DateTimeOffset NextAttemptAt { get; set; }

    public DateTimeOffset? ProcessedAt { get; set; }

    public string? LastError { get; set; }

    /// <summary>W3C trace context of the request that wrote the event, see <see cref="OutboxMessage.TraceParent"/>.</summary>
    public string? TraceParent { get; set; }

    public string? TraceState { get; set; }

    public static OutboxRecord From(OutboxMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return new OutboxRecord
        {
            EventId = message.EventId,
            EventType = message.EventType,
            Payload = message.Payload,
            OccurredAt = message.OccurredAt,
            CreatedAt = message.CreatedAt,
            Status = message.Status.ToString(),
            Attempts = message.Attempts,
            NextAttemptAt = message.NextAttemptAt,
            ProcessedAt = message.ProcessedAt,
            LastError = message.LastError,
            TraceParent = message.TraceParent is { Length: <= TraceParentMaxLength } traceParent ? traceParent : null,
            TraceState = message.TraceState is { Length: <= TraceStateMaxLength } traceState ? traceState : null,
        };
    }

    public OutboxMessage ToMessage() =>
        new(EventId, EventType, Payload, OccurredAt, CreatedAt)
        {
            Status = Enum.Parse<OutboxMessageStatus>(Status),
            Attempts = Attempts,
            NextAttemptAt = NextAttemptAt,
            ProcessedAt = ProcessedAt,
            LastError = LastError,
            TraceParent = TraceParent,
            TraceState = TraceState,
        };
}
