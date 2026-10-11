using System.Collections.Concurrent;
using Shop.BuildingBlocks;

namespace Shop.Warehouse;

internal enum ShipmentStatus
{
    ReadyForPickup,
    InTransit,
    Delivered,
}

internal sealed class Shipment(Guid orderId, string deliveryAddress)
{
    private readonly Lock _gate = new();

    public Guid Id { get; } = Guid.NewGuid();

    public Guid OrderId { get; } = orderId;

    public string DeliveryAddress { get; } = deliveryAddress;

    public ShipmentStatus Status { get; private set; } = ShipmentStatus.ReadyForPickup;

    public string? CourierId { get; private set; }

    public void PickUp(string courierId)
    {
        lock (_gate)
        {
            if (Status != ShipmentStatus.ReadyForPickup)
            {
                throw new DomainException("Shipment has already been picked up.");
            }

            CourierId = courierId;
            Status = ShipmentStatus.InTransit;
        }
    }

    public void Deliver(string courierId)
    {
        lock (_gate)
        {
            if (Status != ShipmentStatus.InTransit || CourierId != courierId)
            {
                throw new DomainException("Only the courier who picked up the shipment can deliver it.");
            }

            Status = ShipmentStatus.Delivered;
        }
    }
}

internal sealed record ShipmentDto(Guid Id, Guid OrderId, string DeliveryAddress, ShipmentStatus Status, string? CourierId)
{
    public static ShipmentDto From(Shipment s) => new(s.Id, s.OrderId, s.DeliveryAddress, s.Status, s.CourierId);
}

internal sealed class ShipmentStore
{
    private readonly ConcurrentDictionary<Guid, Shipment> _byOrder = new();

    /// <summary>Idempotent: one shipment per order even if OrderConfirmed is delivered twice.</summary>
    public Shipment GetOrCreate(Guid orderId, string deliveryAddress) =>
        _byOrder.GetOrAdd(orderId, id => new Shipment(id, deliveryAddress));

    public Shipment? Get(Guid shipmentId) => _byOrder.Values.FirstOrDefault(s => s.Id == shipmentId);

    public IReadOnlyList<Shipment> Find(Func<Shipment, bool> predicate) => [.. _byOrder.Values.Where(predicate)];
}
