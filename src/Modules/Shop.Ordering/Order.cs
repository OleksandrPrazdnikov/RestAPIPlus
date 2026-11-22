using Shop.BuildingBlocks;

namespace Shop.Ordering;

internal enum OrderStatus
{
    Placed,
    Reserved,
    Confirmed,
    Delivered,
    Cancelled,
}

internal sealed record OrderItem(Guid ProductId, string ProductName, decimal UnitPrice, int Quantity)
{
    public decimal LineTotal => UnitPrice * Quantity;
}

/// <summary>Order aggregate: the single place where order status rules live (previously copied into four BLLs).</summary>
internal sealed class Order
{
    private readonly List<OrderItem> _items;

    private Order(Guid id, string customerId, string deliveryAddress, List<OrderItem> items, DateTimeOffset createdAt)
    {
        Id = id;
        CustomerId = customerId;
        DeliveryAddress = deliveryAddress;
        _items = items;
        CreatedAt = createdAt;
    }

    public Guid Id { get; }

    public string CustomerId { get; }

    public string DeliveryAddress { get; }

    public IReadOnlyList<OrderItem> Items => _items;

    public decimal Total => _items.Sum(i => i.LineTotal);

    public OrderStatus Status { get; private set; } = OrderStatus.Placed;

    public string? CancelReason { get; private set; }

    public DateTimeOffset CreatedAt { get; }

    public static Order Place(string customerId, string? deliveryAddress, IReadOnlyCollection<OrderItem> items, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(customerId))
        {
            throw new DomainValidationException("Customer is required.");
        }

        if (string.IsNullOrWhiteSpace(deliveryAddress))
        {
            throw new DomainValidationException("Delivery address is required.");
        }

        if (items.Count == 0)
        {
            throw new DomainValidationException("Order must contain at least one item.");
        }

        if (items.Any(i => i.Quantity <= 0))
        {
            throw new DomainValidationException("Item quantity must be positive.");
        }

        return new Order(Guid.NewGuid(), customerId, deliveryAddress.Trim(), [.. items], now);
    }

    /// <summary>Rebuilds an order loaded from storage; no rules are checked, the data was valid when it was saved.</summary>
    public static Order Restore(
        Guid id,
        string customerId,
        string deliveryAddress,
        IEnumerable<OrderItem> items,
        OrderStatus status,
        string? cancelReason,
        DateTimeOffset createdAt) =>
        new(id, customerId, deliveryAddress, [.. items], createdAt) { Status = status, CancelReason = cancelReason };

    public void MarkReserved() => Transition(OrderStatus.Placed, OrderStatus.Reserved);

    public void Confirm() => Transition(OrderStatus.Reserved, OrderStatus.Confirmed);

    public void MarkDelivered() => Transition(OrderStatus.Confirmed, OrderStatus.Delivered);

    public void Cancel(string reason)
    {
        if (Status is not (OrderStatus.Placed or OrderStatus.Reserved))
        {
            throw new DomainException($"Order in status {Status} cannot be cancelled.");
        }

        Status = OrderStatus.Cancelled;
        CancelReason = reason;
    }

    private void Transition(OrderStatus expected, OrderStatus next)
    {
        if (Status != expected)
        {
            throw new DomainException($"Order must be {expected} to become {next}, but it is {Status}.");
        }

        Status = next;
    }
}
