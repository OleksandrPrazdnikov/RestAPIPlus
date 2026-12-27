using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using LiteDB;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shop.BuildingBlocks;
using Shop.BuildingBlocks.Outbox;
using Shop.Contracts;
using Shop.Ordering;

namespace Shop.Tests;

/// <summary>Transactional outbox of the Ordering module: storage, dispatcher, retries, recovery after a crash.</summary>
public sealed class OutboxTests : IDisposable
{
    private static readonly IntegrationEventTypeRegistry Registry = IntegrationEventTypeRegistry.FromAssemblies(typeof(OrderPlaced).Assembly);

    private readonly ManualTimeProvider _clock = new(new DateTimeOffset(2026, 11, 23, 10, 0, 0, TimeSpan.Zero));
    private readonly RecordingEventBus _bus = new();
    private readonly OutboxOptions _options = new() { RetryDelay = TimeSpan.FromSeconds(1), MaxAttempts = 3 };
    private readonly LiteDatabase _database = new(":memory:");
    private readonly OrderStore _store;
    private readonly OutboxDispatcher _dispatcher;

    public OutboxTests()
    {
        _store = new OrderStore(new OrderingDatabase(_database), Registry, _clock);
        _dispatcher = CreateDispatcher();
    }

    public void Dispose() => _database.Dispose();

    [Fact]
    public void Order_and_its_event_are_stored_together()
    {
        var order = NewOrder();

        _store.Add(order, Placed(order));

        Assert.Equal(OrderStatus.Placed, _store.Get(order.Id)!.Status);
        var message = Assert.Single(_store.Outbox.GetPending(10));
        Assert.Equal("OrderPlaced", message.EventType);
        Assert.Equal(OutboxMessageStatus.Pending, message.Status);
        Assert.Empty(_bus.Published);
    }

    [Fact]
    public void Neither_order_nor_event_is_stored_when_the_outbox_write_fails()
    {
        var first = NewOrder();
        var duplicateEvent = Placed(first);
        _store.Add(first, duplicateEvent);
        var second = NewOrder();

        // Same EventId violates the unique index of the outbox: the whole transaction is rolled back.
        Assert.Throws<LiteException>(() => _store.Add(second, duplicateEvent));

        Assert.Null(_store.Get(second.Id));
        Assert.Single(_store.Outbox.GetPending(10));
    }

    [Fact]
    public void Nothing_is_stored_when_the_change_breaks_a_business_rule()
    {
        var order = NewOrder();
        _store.Add(order);

        Assert.Throws<DomainException>(() => _store.Update(order.Id, o =>
        {
            o.Confirm(); // a Placed order cannot be confirmed
            return [new OrderConfirmed(o.Id, o.CustomerId, o.DeliveryAddress, o.Total)];
        }));

        Assert.Equal(OrderStatus.Placed, _store.Get(order.Id)!.Status);
        Assert.Empty(_store.Outbox.GetPending(10));
    }

    [Fact]
    public async Task Dispatcher_publishes_in_order_and_marks_messages_processed()
    {
        var order = NewOrder();
        var placed = Placed(order);
        _store.Add(order, placed);
        var cancelled = new OrderCancelled(order.Id, "changed my mind");
        _store.Update(order.Id, o =>
        {
            o.Cancel(cancelled.Reason);
            return [cancelled];
        });

        Assert.Equal(2, await _dispatcher.DispatchAsync(_store.Outbox, CancellationToken.None));

        Assert.Equal([placed.EventId, cancelled.EventId], _bus.Published.Select(e => e.EventId));
        Assert.IsType<OrderPlaced>(_bus.Published[0]);
        Assert.Equal(OutboxMessageStatus.Processed, _store.Outbox.Find(placed.EventId)!.Status);
        Assert.Empty(_store.Outbox.GetPending(10));
        Assert.Equal(0, await _dispatcher.DispatchAsync(_store.Outbox, CancellationToken.None));
    }

    [Fact]
    public async Task Failed_publish_is_retried_later_without_letting_newer_events_overtake_it()
    {
        var first = NewOrder();
        var second = NewOrder();
        _store.Add(first, Placed(first));
        _store.Add(second, Placed(second));
        _bus.FailuresLeft = 1;

        Assert.Equal(0, await _dispatcher.DispatchAsync(_store.Outbox, CancellationToken.None));
        var failed = _store.Outbox.Find(_bus.Attempted[0].EventId)!;
        Assert.Equal((OutboxMessageStatus.Pending, 1), (failed.Status, failed.Attempts));
        Assert.Equal(_clock.GetUtcNow().AddSeconds(1), failed.NextAttemptAt);
        Assert.Empty(_bus.Published);

        // Not due yet: the second message waits behind the first one.
        Assert.Equal(0, await _dispatcher.DispatchAsync(_store.Outbox, CancellationToken.None));

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(2, await _dispatcher.DispatchAsync(_store.Outbox, CancellationToken.None));
        Assert.Equal([first.Id, second.Id], _bus.Published.Cast<OrderPlaced>().Select(e => e.OrderId));
    }

    [Fact]
    public async Task Message_is_poisoned_after_max_attempts_and_the_rest_moves_on()
    {
        var stuck = NewOrder();
        var next = NewOrder();
        _store.Add(stuck, Placed(stuck));
        _store.Add(next, Placed(next));
        _bus.FailuresLeft = 3;

        await _dispatcher.DispatchAsync(_store.Outbox, CancellationToken.None);
        _clock.Advance(TimeSpan.FromSeconds(1));
        await _dispatcher.DispatchAsync(_store.Outbox, CancellationToken.None);
        _clock.Advance(TimeSpan.FromSeconds(2));
        await _dispatcher.DispatchAsync(_store.Outbox, CancellationToken.None);

        var poisoned = _store.Outbox.Find(_bus.Attempted[0].EventId)!;
        Assert.Equal((OutboxMessageStatus.Poisoned, 3), (poisoned.Status, poisoned.Attempts));
        Assert.Equal(next.Id, Assert.IsType<OrderPlaced>(Assert.Single(_bus.Published)).OrderId);
    }

    [Fact]
    public async Task Unknown_event_type_is_poisoned_at_once()
    {
        _store.Outbox.Add([new OutboxMessage(Guid.NewGuid(), "PaymentCaptured", "{}", _clock.GetUtcNow(), _clock.GetUtcNow())]);
        var order = NewOrder();
        _store.Add(order, Placed(order));

        Assert.Equal(1, await _dispatcher.DispatchAsync(_store.Outbox, CancellationToken.None));

        Assert.IsType<OrderPlaced>(Assert.Single(_bus.Published));
        Assert.Empty(_store.Outbox.GetPending(10));
    }

    [Fact]
    public async Task Event_survives_a_crash_between_commit_and_publish()
    {
        var file = Path.Combine(Path.GetTempPath(), $"ordering-outbox-{Guid.NewGuid():N}.db");
        try
        {
            var order = NewOrder();
            var placed = Placed(order);
            using (var beforeCrash = new LiteDatabase(file))
            {
                // Saved and committed, but the process "dies" before the dispatcher runs.
                new OrderStore(new OrderingDatabase(beforeCrash), Registry, _clock).Add(order, placed);
            }

            using var afterRestart = new LiteDatabase(file);
            var store = new OrderStore(new OrderingDatabase(afterRestart), Registry, _clock);

            Assert.Equal(1, await _dispatcher.DispatchAsync(store.Outbox, CancellationToken.None));
            Assert.Equal(placed.EventId, Assert.Single(_bus.Published).EventId);
            Assert.Equal(OutboxMessageStatus.Processed, store.Outbox.Find(placed.EventId)!.Status);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task Old_processed_messages_are_cleaned_up()
    {
        var order = NewOrder();
        _store.Add(order, Placed(order));
        await _dispatcher.DispatchAsync(_store.Outbox, CancellationToken.None);

        Assert.Equal(0, _store.Outbox.DeleteProcessedBefore(_clock.GetUtcNow().AddSeconds(-1)));
        Assert.Equal(1, _store.Outbox.DeleteProcessedBefore(_clock.GetUtcNow().AddSeconds(1)));
    }

    [Fact]
    public async Task Relay_publishes_in_the_trace_of_the_request_that_wrote_the_event()
    {
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == MessagingDiagnostics.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);
        var order = NewOrder();
        ActivityTraceId traceId;
        ActivitySpanId requestSpanId;
        using (var request = new Activity("POST /api/v1/orders").SetIdFormat(ActivityIdFormat.W3C).Start())
        {
            (traceId, requestSpanId) = (request.TraceId, request.SpanId);
            _store.Add(order, Placed(order));
        }

        // Later and outside the request, as the background relay does after a failed first attempt.
        Assert.Equal(1, await _dispatcher.DispatchAsync(_store.Outbox, CancellationToken.None));

        var publish = Assert.Single(_bus.PublishedIn);
        Assert.NotNull(publish);
        Assert.Equal(traceId, publish.TraceId);
        Assert.Equal(requestSpanId, publish.ParentSpanId);
    }

    [Fact]
    public void Retry_delay_doubles_up_to_the_maximum()
    {
        var options = new OutboxOptions { RetryDelay = TimeSpan.FromSeconds(1), MaxRetryDelay = TimeSpan.FromSeconds(5) };

        int[] attempts = [1, 2, 3, 4, 30];
        Assert.Equal([1, 2, 4, 5, 5], attempts.Select(a => options.GetRetryDelay(a).TotalSeconds));
    }

    private OutboxDispatcher CreateDispatcher()
    {
        var services = new ServiceCollection().AddSingleton<IEventBus>(_bus).BuildServiceProvider();
        return new OutboxDispatcher(
            services.GetRequiredService<IServiceScopeFactory>(), Registry, Options.Create(_options), _clock, NullLogger<OutboxDispatcher>.Instance);
    }

    private Order NewOrder() =>
        Order.Place("alice", "Kyiv", [new OrderItem(Guid.NewGuid(), "Mug", 9.5m, 2)], _clock.GetUtcNow());

    private static OrderPlaced Placed(Order order) =>
        new(order.Id, order.CustomerId, [.. order.Items.Select(i => new OrderLine(i.ProductId, i.Quantity))], order.Total);

    private sealed class RecordingEventBus : IEventBus
    {
        public List<IIntegrationEvent> Attempted { get; } = [];

        public List<IIntegrationEvent> Published { get; } = [];

        public int FailuresLeft { get; set; }

        /// <summary>The span each published event was handed to the transport in.</summary>
        public List<Activity?> PublishedIn { get; } = [];

        public Task PublishAsync<TEvent>(TEvent integrationEvent, CancellationToken cancellationToken = default)
            where TEvent : IIntegrationEvent
        {
            Assert.Equal(typeof(TEvent), integrationEvent.GetType());
            Attempted.Add(integrationEvent);
            if (FailuresLeft > 0)
            {
                FailuresLeft--;
                throw new InvalidOperationException("broker unavailable");
            }

            Published.Add(integrationEvent);
            PublishedIn.Add(Activity.Current);
            return Task.CompletedTask;
        }
    }
}

/// <summary>The background relay publishes events that were committed but never dispatched (as after a crash).</summary>
public sealed class OutboxRelayTests(ShopApiFactory factory) : IClassFixture<ShopApiFactory>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    [Fact]
    public async Task Relay_publishes_an_event_left_in_the_outbox()
    {
        var staff = factory.CreateClientFor("olga", "backoffice", "warehouse");
        var created = await staff.PostAsJsonAsync("/api/catalog/products", new { name = $"Relay {Guid.NewGuid():N}", price = 3m });
        var product = (await created.Content.ReadFromJsonAsync<ProductResponse>(Json))!;
        (await staff.PostAsJsonAsync($"/api/warehouse/stock/{product.Id}/receipts", new { quantity = 5 })).EnsureSuccessStatusCode();

        // Write an order and its OrderPlaced straight to the store, without dispatching: only the relay can publish it.
        var store = factory.Services.GetRequiredService<OrderStore>();
        var order = Order.Place("alice", "Kyiv", [new OrderItem(product.Id, "Relay", 3m, 2)], DateTimeOffset.UtcNow);
        store.Add(order, new OrderPlaced(order.Id, order.CustomerId, [new OrderLine(product.Id, 2)], order.Total));

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (store.Get(order.Id)!.Status != OrderStatus.Reserved)
        {
            await Task.Delay(100, timeout.Token);
        }

        var stock = await staff.GetFromJsonAsync<List<StockResponse>>("/api/warehouse/stock", Json);
        Assert.Equal(3, stock!.Single(s => s.ProductId == product.Id).Available);
    }

    private sealed record ProductResponse(Guid Id, string Name, decimal Price);

    private sealed record StockResponse(Guid ProductId, int OnHand, int Reserved, int Available);
}

internal sealed class ManualTimeProvider(DateTimeOffset now) : TimeProvider
{
    private DateTimeOffset _now = now;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}
