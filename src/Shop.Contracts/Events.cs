using Shop.BuildingBlocks;

namespace Shop.Contracts;

public sealed record OrderLine(Guid ProductId, int Quantity);

public sealed record OrderPlaced(Guid OrderId, string CustomerId, IReadOnlyList<OrderLine> Lines, decimal Total) : IntegrationEvent;

public sealed record StockReserved(Guid OrderId) : IntegrationEvent;

public sealed record StockReservationFailed(Guid OrderId, string Reason) : IntegrationEvent;

public sealed record OrderConfirmed(Guid OrderId, string CustomerId, string DeliveryAddress, decimal Total) : IntegrationEvent;

public sealed record OrderCancelled(Guid OrderId, string Reason) : IntegrationEvent;

public sealed record ShipmentDelivered(Guid OrderId, Guid ShipmentId, string CourierId) : IntegrationEvent;
