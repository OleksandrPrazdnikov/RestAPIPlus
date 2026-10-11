using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Shop.BuildingBlocks;
using Shop.Contracts;

namespace Shop.Warehouse;

internal sealed record ReceiveStockRequest(int Quantity);

/// <summary>Storage and Delivery: replaces the direct DB access of the WinForms Warehouse App.</summary>
public sealed class WarehouseModule : IModule
{
    public void Register(IServiceCollection services)
    {
        services.AddSingleton<Inventory>();
        services.AddSingleton<ShipmentStore>();
        services.AddScoped<WarehouseEventHandlers>();
        services.AddScoped<IIntegrationEventConsumer<OrderPlaced>>(sp => sp.GetRequiredService<WarehouseEventHandlers>());
        services.AddScoped<IIntegrationEventConsumer<OrderConfirmed>>(sp => sp.GetRequiredService<WarehouseEventHandlers>());
        services.AddScoped<IIntegrationEventConsumer<OrderCancelled>>(sp => sp.GetRequiredService<WarehouseEventHandlers>());
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        // Warehouse desktop app (WinForms) now talks to this API instead of the database.
        var warehouse = endpoints.MapGroup("/api/warehouse").WithTags("Warehouse").RequireAuthorization(Roles.Warehouse);

        warehouse.MapGet("/stock", (Inventory inventory) => inventory.Snapshot());

        warehouse.MapPost("/stock/{productId:guid}/receipts", async (Guid productId, ReceiveStockRequest request, Inventory inventory, IProductCatalog catalog, CancellationToken ct) =>
        {
            if (await catalog.FindAsync(productId, ct).ConfigureAwait(false) is null)
            {
                return Results.NotFound();
            }

            inventory.Receive(productId, request.Quantity);
            return Results.NoContent();
        });

        warehouse.MapGet("/shipments", (ShipmentStore store) => store.Find(_ => true).Select(ShipmentDto.From));

        // Couriers App.
        var courier = endpoints.MapGroup("/api/courier/shipments").WithTags("Courier").RequireAuthorization(Roles.Courier);

        courier.MapGet("/", (ClaimsPrincipal user, ShipmentStore store) =>
        {
            var courierId = user.GetUserId();
            return store.Find(s => s.Status == ShipmentStatus.ReadyForPickup || (s.CourierId == courierId && s.Status == ShipmentStatus.InTransit))
                .Select(ShipmentDto.From);
        });

        courier.MapPost("/{id:guid}/pickup", (Guid id, ClaimsPrincipal user, ShipmentStore store) =>
        {
            if (store.Get(id) is not { } shipment)
            {
                return Results.NotFound();
            }

            shipment.PickUp(user.GetUserId());
            return Results.Ok(ShipmentDto.From(shipment));
        });

        courier.MapPost("/{id:guid}/deliver", async (Guid id, ClaimsPrincipal user, ShipmentStore store, IEventBus bus, CancellationToken ct) =>
        {
            if (store.Get(id) is not { } shipment)
            {
                return Results.NotFound();
            }

            var courierId = user.GetUserId();
            shipment.Deliver(courierId);
            await bus.PublishAsync(new ShipmentDelivered(shipment.OrderId, shipment.Id, courierId), ct).ConfigureAwait(false);
            return Results.Ok(ShipmentDto.From(shipment));
        });
    }
}

internal sealed class WarehouseEventHandlers(Inventory inventory, ShipmentStore shipments, IEventBus bus) :
    IIntegrationEventConsumer<OrderPlaced>,
    IIntegrationEventConsumer<OrderConfirmed>,
    IIntegrationEventConsumer<OrderCancelled>
{
    public Task HandleAsync(OrderPlaced integrationEvent, CancellationToken cancellationToken) =>
        inventory.TryReserve(integrationEvent.OrderId, integrationEvent.Lines, out var reason)
            ? bus.PublishAsync(new StockReserved(integrationEvent.OrderId), cancellationToken)
            : bus.PublishAsync(new StockReservationFailed(integrationEvent.OrderId, reason!), cancellationToken);

    public Task HandleAsync(OrderConfirmed integrationEvent, CancellationToken cancellationToken)
    {
        inventory.Commit(integrationEvent.OrderId);
        shipments.GetOrCreate(integrationEvent.OrderId, integrationEvent.DeliveryAddress);
        return Task.CompletedTask;
    }

    public Task HandleAsync(OrderCancelled integrationEvent, CancellationToken cancellationToken)
    {
        inventory.Release(integrationEvent.OrderId);
        return Task.CompletedTask;
    }
}
