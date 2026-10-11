using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Shop.BuildingBlocks;
using Shop.Contracts;

namespace Shop.Reporting;

internal sealed record DailySales(DateOnly Date, int ConfirmedOrders, decimal Revenue, int CancelledOrders, int DeliveredOrders);

/// <summary>
/// Read model built from integration events. The 3rd-party reporting service reads this
/// (or a data warehouse fed by the same events) instead of querying the operational databases.
/// </summary>
internal sealed class SalesReadModel :
    IIntegrationEventConsumer<OrderConfirmed>,
    IIntegrationEventConsumer<OrderCancelled>,
    IIntegrationEventConsumer<ShipmentDelivered>
{
    private readonly ConcurrentDictionary<Guid, byte> _processed = new();
    private readonly ConcurrentDictionary<DateOnly, DailySales> _days = new();

    public Task HandleAsync(OrderConfirmed integrationEvent, CancellationToken cancellationToken) =>
        Apply(integrationEvent, d => d with { ConfirmedOrders = d.ConfirmedOrders + 1, Revenue = d.Revenue + integrationEvent.Total });

    public Task HandleAsync(OrderCancelled integrationEvent, CancellationToken cancellationToken) =>
        Apply(integrationEvent, d => d with { CancelledOrders = d.CancelledOrders + 1 });

    public Task HandleAsync(ShipmentDelivered integrationEvent, CancellationToken cancellationToken) =>
        Apply(integrationEvent, d => d with { DeliveredOrders = d.DeliveredOrders + 1 });

    public IReadOnlyList<DailySales> Query(DateOnly from, DateOnly to) =>
        [.. _days.Values.Where(d => d.Date >= from && d.Date <= to).OrderBy(d => d.Date)];

    private Task Apply(IIntegrationEvent integrationEvent, Func<DailySales, DailySales> update)
    {
        // Deduplicate by event id: brokers deliver at-least-once.
        if (_processed.TryAdd(integrationEvent.EventId, 0))
        {
            var date = DateOnly.FromDateTime(integrationEvent.OccurredAt.UtcDateTime);
            _days.AddOrUpdate(date, d => update(new DailySales(d, 0, 0, 0, 0)), (_, current) => update(current));
        }

        return Task.CompletedTask;
    }
}

public sealed class ReportingModule : IModule
{
    public void Register(IServiceCollection services)
    {
        services.AddSingleton<SalesReadModel>();
        services.AddSingleton<IIntegrationEventConsumer<OrderConfirmed>>(sp => sp.GetRequiredService<SalesReadModel>());
        services.AddSingleton<IIntegrationEventConsumer<OrderCancelled>>(sp => sp.GetRequiredService<SalesReadModel>());
        services.AddSingleton<IIntegrationEventConsumer<ShipmentDelivered>>(sp => sp.GetRequiredService<SalesReadModel>());
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/api/reports/sales", (DateOnly? from, DateOnly? to, SalesReadModel model, TimeProvider clock) =>
            {
                var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
                return model.Query(from ?? today.AddDays(-30), to ?? today);
            })
            .WithTags("Reporting")
            .RequireAuthorization(Roles.Reporting);
}
