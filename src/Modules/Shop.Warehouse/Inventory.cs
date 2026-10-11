using Shop.BuildingBlocks;
using Shop.Contracts;

namespace Shop.Warehouse;

internal sealed record StockSnapshot(Guid ProductId, int OnHand, int Reserved, int Available);

/// <summary>
/// Stock per product plus reservations per order. All mutations go through one lock, so a
/// reservation of several lines is all-or-nothing and two orders cannot oversell the same item.
/// </summary>
internal sealed class Inventory
{
    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, (int OnHand, int Reserved)> _stock = [];
    private readonly Dictionary<Guid, IReadOnlyList<OrderLine>> _reservations = [];

    public void Receive(Guid productId, int quantity)
    {
        if (quantity <= 0)
        {
            throw new DomainValidationException("Received quantity must be positive.");
        }

        lock (_gate)
        {
            var (onHand, reserved) = _stock.GetValueOrDefault(productId);
            _stock[productId] = (onHand + quantity, reserved);
        }
    }

    public bool TryReserve(Guid orderId, IReadOnlyList<OrderLine> lines, out string? failureReason)
    {
        lock (_gate)
        {
            if (_reservations.ContainsKey(orderId))
            {
                failureReason = null;
                return true;
            }

            foreach (var line in lines)
            {
                var (onHand, reserved) = _stock.GetValueOrDefault(line.ProductId);
                if (onHand - reserved < line.Quantity)
                {
                    failureReason = $"Not enough stock for product {line.ProductId}.";
                    return false;
                }
            }

            foreach (var line in lines)
            {
                var (onHand, reserved) = _stock[line.ProductId];
                _stock[line.ProductId] = (onHand, reserved + line.Quantity);
            }

            _reservations[orderId] = lines;
            failureReason = null;
            return true;
        }
    }

    /// <summary>Returns reserved items to the available stock (order cancelled).</summary>
    public void Release(Guid orderId) => Settle(orderId, consume: false);

    /// <summary>Takes reserved items off the shelf (order confirmed and handed to delivery).</summary>
    public bool Commit(Guid orderId) => Settle(orderId, consume: true);

    public IReadOnlyList<StockSnapshot> Snapshot()
    {
        lock (_gate)
        {
            return [.. _stock.Select(s => new StockSnapshot(s.Key, s.Value.OnHand, s.Value.Reserved, s.Value.OnHand - s.Value.Reserved))];
        }
    }

    private bool Settle(Guid orderId, bool consume)
    {
        lock (_gate)
        {
            if (!_reservations.Remove(orderId, out var lines))
            {
                return false;
            }

            foreach (var line in lines)
            {
                var (onHand, reserved) = _stock[line.ProductId];
                _stock[line.ProductId] = (consume ? onHand - line.Quantity : onHand, reserved - line.Quantity);
            }

            return true;
        }
    }
}
