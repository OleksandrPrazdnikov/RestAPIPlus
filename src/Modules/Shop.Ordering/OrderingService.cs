using Shop.BuildingBlocks;
using Shop.BuildingBlocks.Outbox;
using Shop.Contracts;

namespace Shop.Ordering;

internal sealed record PlaceOrderItem(Guid ProductId, int Quantity);

internal sealed record PlaceOrderRequest(string? DeliveryAddress, IReadOnlyList<PlaceOrderItem>? Items);

internal sealed record RejectOrderRequest(string? Reason);

/// <summary>
/// Order use cases. Each one saves the order and its events in one transaction (see <see cref="OrderStore"/>)
/// and then asks the outbox dispatcher to publish the events right away. If publishing fails or the process
/// stops at that moment, the events stay in the outbox and the background relay publishes them later.
/// </summary>
internal sealed class OrderingService(OrderStore orders, IProductCatalog catalog, OutboxDispatcher outbox, TimeProvider clock)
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
        var lines = order.Items.Select(i => new OrderLine(i.ProductId, i.Quantity)).ToList();
        orders.Add(order, new OrderPlaced(order.Id, order.CustomerId, lines, order.Total));

        await outbox.TryDispatchAsync(orders.Outbox, cancellationToken).ConfigureAwait(false);

        // With the in-process transport Warehouse has already answered, so the order may be Reserved or Cancelled now.
        return orders.Get(order.Id) ?? order;
    }

    public Task<Order?> ConfirmAsync(Guid orderId, CancellationToken cancellationToken) =>
        ChangeAsync(orderId, order =>
        {
            order.Confirm();
            return [new OrderConfirmed(order.Id, order.CustomerId, order.DeliveryAddress, order.Total)];
        }, cancellationToken);

    public Task<Order?> RejectAsync(Guid orderId, string? reason, CancellationToken cancellationToken)
    {
        var cancelReason = string.IsNullOrWhiteSpace(reason) ? "Rejected by back office" : reason;
        return ChangeAsync(orderId, order =>
        {
            order.Cancel(cancelReason);
            return [new OrderCancelled(order.Id, cancelReason)];
        }, cancellationToken);
    }

    private async Task<Order?> ChangeAsync(Guid orderId, Func<Order, IReadOnlyCollection<IIntegrationEvent>> change, CancellationToken cancellationToken)
    {
        if (orders.Update(orderId, change) is null)
        {
            return null;
        }

        await outbox.TryDispatchAsync(orders.Outbox, cancellationToken).ConfigureAwait(false);
        return orders.Get(orderId);
    }
}

/// <summary>Reacts to Warehouse events. Handlers are idempotent: a redelivered event is ignored.</summary>
internal sealed class OrderingEventHandlers(OrderStore orders, OutboxDispatcher outbox) :
    IIntegrationEventConsumer<StockReserved>,
    IIntegrationEventConsumer<StockReservationFailed>,
    IIntegrationEventConsumer<ShipmentDelivered>
{
    public Task HandleAsync(StockReserved integrationEvent, CancellationToken cancellationToken)
    {
        orders.Update(integrationEvent.OrderId, order =>
        {
            if (order.Status == OrderStatus.Placed)
            {
                order.MarkReserved();
            }

            return [];
        });
        return Task.CompletedTask;
    }

    public async Task HandleAsync(StockReservationFailed integrationEvent, CancellationToken cancellationToken)
    {
        IIntegrationEvent[] Cancel(Order order)
        {
            if (order.Status != OrderStatus.Placed)
            {
                return [];
            }

            order.Cancel(integrationEvent.Reason);
            return [new OrderCancelled(order.Id, integrationEvent.Reason)];
        }

        if (orders.Update(integrationEvent.OrderId, Cancel) is not null)
        {
            await outbox.TryDispatchAsync(orders.Outbox, cancellationToken).ConfigureAwait(false);
        }
    }

    public Task HandleAsync(ShipmentDelivered integrationEvent, CancellationToken cancellationToken)
    {
        orders.Update(integrationEvent.OrderId, order =>
        {
            if (order.Status == OrderStatus.Confirmed)
            {
                order.MarkDelivered();
            }

            return [];
        });
        return Task.CompletedTask;
    }
}
