using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Shop.BuildingBlocks;
using Shop.BuildingBlocks.Outbox;
using Shop.Contracts;

namespace Shop.Ordering;

internal sealed record OrderDto(
    Guid Id,
    string CustomerId,
    string DeliveryAddress,
    OrderStatus Status,
    decimal Total,
    string? CancelReason,
    DateTimeOffset CreatedAt,
    IReadOnlyList<OrderItem> Items)
{
    public static OrderDto From(Order o) =>
        new(o.Id, o.CustomerId, o.DeliveryAddress, o.Status, o.Total, o.CancelReason, o.CreatedAt, o.Items);
}

public sealed class OrderingModule : IModule
{
    public void Register(IServiceCollection services)
    {
        services.AddSingleton<OrderingDatabase>();
        services.AddSingleton<OrderStore>();
        services.AddSingleton<IOutboxStore>(sp => sp.GetRequiredService<OrderStore>().Outbox);
        services.AddScoped<OrderingService>();
        services.AddScoped<OrderingEventHandlers>();
        services.AddScoped<IIntegrationEventConsumer<StockReserved>>(sp => sp.GetRequiredService<OrderingEventHandlers>());
        services.AddScoped<IIntegrationEventConsumer<StockReservationFailed>>(sp => sp.GetRequiredService<OrderingEventHandlers>());
        services.AddScoped<IIntegrationEventConsumer<ShipmentDelivered>>(sp => sp.GetRequiredService<OrderingEventHandlers>());
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        // Online Shop and Customers App.
        var customer = endpoints.MapGroup("/api/orders").WithTags("Orders").RequireAuthorization(Roles.Customer);

        customer.MapPost("/", async (PlaceOrderRequest request, ClaimsPrincipal user, OrderingService service, CancellationToken ct) =>
        {
            var order = await service.PlaceAsync(user.GetUserId(), request, ct).ConfigureAwait(false);
            return Results.Created($"/api/orders/{order.Id}", OrderDto.From(order));
        });

        customer.MapGet("/", (ClaimsPrincipal user, OrderStore store) =>
        {
            var userId = user.GetUserId();
            return store.Find(o => o.CustomerId == userId).Select(OrderDto.From);
        });

        // Ownership check: a customer cannot read a foreign order by guessing its id.
        customer.MapGet("/{id:guid}", (Guid id, ClaimsPrincipal user, OrderStore store) =>
            store.Get(id) is { } order && order.CustomerId == user.GetUserId()
                ? Results.Ok(OrderDto.From(order))
                : Results.NotFound());

        // BackOffice: order processing.
        var backOffice = endpoints.MapGroup("/api/backoffice/orders").WithTags("BackOffice").RequireAuthorization(Roles.BackOffice);

        backOffice.MapGet("/", (OrderStatus? status, OrderStore store) =>
            store.Find(o => status is null || o.Status == status).Select(OrderDto.From));

        backOffice.MapPost("/{id:guid}/confirm", async (Guid id, OrderingService service, CancellationToken ct) =>
            await service.ConfirmAsync(id, ct).ConfigureAwait(false) is { } order ? Results.Ok(OrderDto.From(order)) : Results.NotFound());

        backOffice.MapPost("/{id:guid}/reject", async (Guid id, RejectOrderRequest request, OrderingService service, CancellationToken ct) =>
            await service.RejectAsync(id, request.Reason, ct).ConfigureAwait(false) is { } order ? Results.Ok(OrderDto.From(order)) : Results.NotFound());
    }
}
