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
        };
}
