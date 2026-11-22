using LiteDB;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Shop.BuildingBlocks;
using Shop.BuildingBlocks.Outbox;

namespace Shop.Ordering;

/// <summary>
/// Ordering's own database (LiteDB): orders and the module's outbox live in one file, so they can be
/// written in one transaction. Connection string <c>Ordering:Database</c>; default <c>App_Data/ordering.db</c>
/// under the content root, <c>:memory:</c> for tests.
/// </summary>
internal sealed class OrderingDatabase : IDisposable
{
    public const string ConfigurationKey = "Ordering:Database";

    public OrderingDatabase(IConfiguration configuration, IHostEnvironment environment)
    {
        var connectionString = new ConnectionString(
            configuration[ConfigurationKey] ?? Path.Combine(environment.ContentRootPath, "App_Data", "ordering.db"));
        if (connectionString.Filename is not (":memory:" or ":temp:") && Path.GetDirectoryName(Path.GetFullPath(connectionString.Filename)) is { } directory)
        {
            Directory.CreateDirectory(directory);
        }

        Database = new LiteDatabase(connectionString);
    }

    internal OrderingDatabase(ILiteDatabase database) => Database = database;

    public ILiteDatabase Database { get; }

    public void Dispose() => Database.Dispose();
}

/// <summary>
/// Ordering's storage. Every change of an order is saved together with the integration events it produces,
/// in one LiteDB transaction (transactional outbox): either both are stored or neither is.
/// </summary>
internal sealed class OrderStore
{
    private readonly ILiteDatabase _database;
    private readonly ILiteCollection<BsonDocument> _orders;
    private readonly IntegrationEventTypeRegistry _registry;
    private readonly TimeProvider _clock;

    // Read-modify-write of one order must not interleave with another (an HTTP request and a broker
    // handler can touch the same order at the same time).
    private readonly Lock _writeGate = new();

    public OrderStore(OrderingDatabase database, IntegrationEventTypeRegistry registry, TimeProvider clock)
    {
        _database = database.Database;
        _orders = _database.GetCollection("orders");
        _orders.EnsureIndex("customerId");
        _registry = registry;
        _clock = clock;
        Outbox = new LiteDbOutboxStore(_database, "Ordering");
    }

    public LiteDbOutboxStore Outbox { get; }

    public void Add(Order order, params IIntegrationEvent[] events)
    {
        lock (_writeGate)
        {
            Save(order, events);
        }
    }

    /// <summary>
    /// Loads the order, applies <paramref name="change"/> and saves the order with the events it returns, atomically.
    /// If <paramref name="change"/> throws (a business rule is broken) nothing is saved.
    /// </summary>
    /// <returns>The saved order, or <see langword="null"/> when it does not exist.</returns>
    public Order? Update(Guid id, Func<Order, IReadOnlyCollection<IIntegrationEvent>> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (_writeGate)
        {
            if (Get(id) is not { } order)
            {
                return null;
            }

            var events = change(order);
            Save(order, events);
            return order;
        }
    }

    public Order? Get(Guid id) => _orders.FindById(id) is { } document ? ToOrder(document) : null;

    public IReadOnlyList<Order> Find(Func<Order, bool> predicate) =>
        [.. _orders.FindAll().Select(ToOrder).Where(predicate).OrderByDescending(o => o.CreatedAt)];

    private void Save(Order order, IReadOnlyCollection<IIntegrationEvent> events)
    {
        var now = _clock.GetUtcNow();
        var messages = events.Select(e => OutboxMessage.Create(e, _registry, now)).ToList();

        if (!_database.BeginTrans())
        {
            throw new InvalidOperationException("A LiteDB transaction is already open on this thread.");
        }

        try
        {
            _orders.Upsert(ToDocument(order));
            Outbox.Add(messages);
            _database.Commit();
        }
        catch
        {
            _database.Rollback();
            throw;
        }
    }

    private static BsonDocument ToDocument(Order order) => new()
    {
        ["_id"] = order.Id,
        ["customerId"] = order.CustomerId,
        ["deliveryAddress"] = order.DeliveryAddress,
        ["status"] = order.Status.ToString(),
        ["cancelReason"] = order.CancelReason ?? BsonValue.Null,
        ["createdAt"] = order.CreatedAt.UtcTicks,
        ["items"] = new BsonArray(order.Items.Select(i => new BsonDocument
        {
            ["productId"] = i.ProductId,
            ["productName"] = i.ProductName,
            ["unitPrice"] = i.UnitPrice,
            ["quantity"] = i.Quantity,
        })),
    };

    private static Order ToOrder(BsonDocument d) => Order.Restore(
        d["_id"].AsGuid,
        d["customerId"].AsString,
        d["deliveryAddress"].AsString,
        d["items"].AsArray.Select(i => new OrderItem(i["productId"].AsGuid, i["productName"].AsString, i["unitPrice"].AsDecimal, i["quantity"].AsInt32)),
        Enum.Parse<OrderStatus>(d["status"].AsString),
        d["cancelReason"].IsNull ? null : d["cancelReason"].AsString,
        new DateTimeOffset(d["createdAt"].AsInt64, TimeSpan.Zero));
}
