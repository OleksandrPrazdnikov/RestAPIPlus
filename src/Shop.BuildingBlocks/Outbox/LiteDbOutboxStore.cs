using LiteDB;

namespace Shop.BuildingBlocks.Outbox;

/// <summary>
/// Outbox kept as a collection in the module's LiteDB database, so a module writes its data and its
/// events in one LiteDB transaction (<see cref="Add"/> is called inside <c>BeginTrans</c>/<c>Commit</c>).
/// Times are stored as UTC ticks to keep them exact.
/// </summary>
public sealed class LiteDbOutboxStore : IOutboxStore
{
    private readonly ILiteCollection<BsonDocument> _messages;

    public LiteDbOutboxStore(ILiteDatabase database, string name, string collectionName = "outbox")
    {
        ArgumentNullException.ThrowIfNull(database);
        Name = name;
        _messages = database.GetCollection(collectionName, BsonAutoId.ObjectId);
        _messages.EnsureIndex("eventId", unique: true);
        _messages.EnsureIndex("status");
    }

    public string Name { get; }

    /// <summary>Adds messages. Call it inside the transaction that saves the module's data.</summary>
    public void Add(IEnumerable<OutboxMessage> messages)
    {
        ArgumentNullException.ThrowIfNull(messages);
        foreach (var message in messages)
        {
            _messages.Insert(ToDocument(message));
        }
    }

    public IReadOnlyList<OutboxMessage> GetPending(int maxCount) =>
        [.. _messages.Query()
            .Where("$.status = @0", nameof(OutboxMessageStatus.Pending))
            .OrderBy("$._id")
            .Limit(maxCount)
            .ToList()
            .Select(FromDocument)];

    public OutboxMessage? Find(Guid eventId) =>
        _messages.FindOne(Query.EQ("eventId", eventId)) is { } document ? FromDocument(document) : null;

    public void MarkProcessed(Guid eventId, DateTimeOffset processedAt) =>
        Update(eventId, d =>
        {
            d["status"] = nameof(OutboxMessageStatus.Processed);
            d["processedAt"] = processedAt.UtcTicks;
        });

    public void MarkFailed(Guid eventId, int attempts, string lastError, DateTimeOffset nextAttemptAt, bool poisoned) =>
        Update(eventId, d =>
        {
            d["status"] = poisoned ? nameof(OutboxMessageStatus.Poisoned) : nameof(OutboxMessageStatus.Pending);
            d["attempts"] = attempts;
            d["lastError"] = lastError;
            d["nextAttemptAt"] = nextAttemptAt.UtcTicks;
        });

    public int DeleteProcessedBefore(DateTimeOffset cutoff) =>
        _messages.DeleteMany(Query.And(
            Query.EQ("status", nameof(OutboxMessageStatus.Processed)),
            Query.LT("processedAt", cutoff.UtcTicks)));

    private void Update(Guid eventId, Action<BsonDocument> change)
    {
        var document = _messages.FindOne(Query.EQ("eventId", eventId))
            ?? throw new InvalidOperationException($"Outbox message {eventId} not found in {Name}.");
        change(document);
        _messages.Update(document);
    }

    private static BsonDocument ToDocument(OutboxMessage m) => new()
    {
        ["eventId"] = m.EventId,
        ["eventType"] = m.EventType,
        ["payload"] = m.Payload,
        ["occurredAt"] = m.OccurredAt.UtcTicks,
        ["createdAt"] = m.CreatedAt.UtcTicks,
        ["status"] = m.Status.ToString(),
        ["attempts"] = m.Attempts,
        ["nextAttemptAt"] = m.NextAttemptAt.UtcTicks,
        ["processedAt"] = m.ProcessedAt is { } processedAt ? new BsonValue(processedAt.UtcTicks) : BsonValue.Null,
        ["lastError"] = m.LastError ?? BsonValue.Null,
        ["traceParent"] = m.TraceParent ?? BsonValue.Null,
        ["traceState"] = m.TraceState ?? BsonValue.Null,
    };

    private static OutboxMessage FromDocument(BsonDocument d) =>
        new(d["eventId"].AsGuid, d["eventType"].AsString, d["payload"].AsString, FromTicks(d["occurredAt"]), FromTicks(d["createdAt"]))
        {
            Status = Enum.Parse<OutboxMessageStatus>(d["status"].AsString),
            Attempts = d["attempts"].AsInt32,
            NextAttemptAt = FromTicks(d["nextAttemptAt"]),
            ProcessedAt = d["processedAt"].IsNull ? null : FromTicks(d["processedAt"]),
            LastError = d["lastError"].IsNull ? null : d["lastError"].AsString,
            TraceParent = OptionalString(d, "traceParent"),
            TraceState = OptionalString(d, "traceState"),
        };

    // Rows written before tracing was added have no such field.
    private static string? OptionalString(BsonDocument d, string field) =>
        d.TryGetValue(field, out var value) && value.IsString ? value.AsString : null;

    private static DateTimeOffset FromTicks(BsonValue value) => new(value.AsInt64, TimeSpan.Zero);
}
