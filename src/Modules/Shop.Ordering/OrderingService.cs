using System.Collections.Concurrent;
using Shop.BuildingBlocks;
using Shop.Contracts;

namespace Shop.Ordering;

internal sealed record PlaceOrderItem(Guid ProductId, int Quantity);

internal sealed record PlaceOrderRequest(string? DeliveryAddress, IReadOnlyList<PlaceOrderItem>? Items);

internal sealed record RejectOrderRequest(string? Reason);

/// <summary>Ordering's own storage. In production: a separate database/schema owned only by this module.</summary>
internal sealed class OrderStore
{
    private readonly ConcurrentDictionary<Guid, Order> _orders = new();

    public void Add(Order order) => _orders[order.Id] = order;

    public Order? Get(Guid id) => _orders.GetValueOrDefault(id);

    public IReadOnlyList<Order> Find(Func<Order, bool> predicate) =>
        [.. _orders.Values.Where(predicate).OrderByDescending(o => o.CreatedAt)];
}

internal sealed class OrderingService(OrderStore orders, IProductCatalog catalog, IEventBus bus, TimeProvider clock)
{
    public async Task<Order> PlaceAsync(string customerId, PlaceOrderRequest request, CancellationToken cancellationToken)
    {
        var requested = request.Items ?? [];
        if (requested.Any(i => i.Quantity <= 0))
        {
            throw new DomainValidationException("Item quantity must be positive.");
        }

        var items = new List<OrderItem>();
        foreach (var group in requested.GroupBy(i => i.ProductId))
        {
            // Prices always come from the catalog, never from the client.
            var product = await catalog.FindAsync(group.Key, cancellationToken).ConfigureAwait(false);
            if (product is not { IsActive: true })
            {
                throw new DomainValidationException($"Product {group.Key} is not available.");
            }

            items.Add(new OrderItem(product.Id, product.Name, product.Price, group.Sum(i => i.Quantity)));
        }

        var order = Order.Place(customerId, request.DeliveryAddress, items, clock.GetUtcNow());
        orders.Add(order);

        var lines = order.Items.Select(i => new OrderLine(i.ProductId, i.Quantity)).ToList();
        await bus.PublishAsync(new OrderPlaced(order.Id, order.CustomerId, lines, order.Total), cancellationToken).ConfigureAwait(false);
        return order;
    }

    public async Task<Order?> ConfirmAsync(Guid orderId, CancellationToken cancellationToken)
    {
        if (orders.Get(orderId) is not { } order)
        {
            return null;
        }

        order.Confirm();
        await bus.PublishAsync(new OrderConfirmed(order.Id, order.CustomerId, order.DeliveryAddress, order.Total), cancellationToken).ConfigureAwait(false);
        return order;
    }

    public async Task<Order?> RejectAsync(Guid orderId, string? reason, CancellationToken cancellationToken)
    {
        if (orders.Get(orderId) is not { } order)
        {
            return null;
        }

        var cancelReason = string.IsNullOrWhiteSpace(reason) ? "Rejected by back office" : reason;
        order.Cancel(cancelReason);
        await bus.PublishAsync(new OrderCancelled(order.Id, cancelReason), cancellationToken).ConfigureAwait(false);
        return order;
    }
}

/// <summary>Reacts to Warehouse events. Handlers are idempotent: a redelivered event is ignored.</summary>
internal sealed class OrderingEventHandlers(OrderStore orders, IEventBus bus) :
    IIntegrationEventConsumer<StockReserved>,
    IIntegrationEventConsumer<StockReservationFailed>,
    IIntegrationEventConsumer<ShipmentDelivered>
{
    public Task HandleAsync(StockReserved integrationEvent, CancellationToken cancellationToken)
    {
        if (orders.Get(integrationEvent.OrderId) is { Status: OrderStatus.Placed } order)
        {
            order.MarkReserved();
        }

        return Task.CompletedTask;
    }

    public async Task HandleAsync(StockReservationFailed integrationEvent, CancellationToken cancellationToken)
    {
        if (orders.Get(integrationEvent.OrderId) is { Status: OrderStatus.Placed } order)
        {
            order.Cancel(integrationEvent.Reason);
            await bus.PublishAsync(new OrderCancelled(order.Id, integrationEvent.Reason), cancellationToken).ConfigureAwait(false);
        }
    }

    public Task HandleAsync(ShipmentDelivered integrationEvent, CancellationToken cancellationToken)
    {
        if (orders.Get(integrationEvent.OrderId) is { Status: OrderStatus.Confirmed } order)
        {
            order.MarkDelivered();
        }

        return Task.CompletedTask;
    }
}
