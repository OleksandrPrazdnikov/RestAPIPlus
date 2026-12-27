using System.Diagnostics;
using CartService.Application.Abstractions;
using CatalogService.Contracts;
using Microsoft.Extensions.Logging;
using Shop.BuildingBlocks;

namespace CartService.Infrastructure.Messaging;

/// <summary>
/// Listener side of the catalog integration: a product changed in the catalog, so its lines in the carts get the new
/// name, price and image. An exception here makes the broker client abandon the message, which is redelivered after a
/// back-off and dead-lettered after <c>MaxDeliveryCount</c> attempts.
/// </summary>
internal sealed partial class ProductUpdatedConsumer(IProductChangeHandler handler, ILogger<ProductUpdatedConsumer> logger)
    : IIntegrationEventConsumer<ProductUpdated>
{
    public async Task HandleAsync(ProductUpdated integrationEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        // Searchable in Application Insights: which product a message was about (customDimensions of the span).
        Activity.Current?.SetTag("shop.product.id", integrationEvent.ProductId);
        Activity.Current?.SetTag("shop.event.id", integrationEvent.EventId.ToString());

        var change = new ProductChange(
            integrationEvent.ProductId,
            integrationEvent.Version,
            integrationEvent.Name,
            integrationEvent.Price,
            integrationEvent.Image);
        var result = await handler.ApplyAsync(change, cancellationToken).ConfigureAwait(false);

        if (result.Applied)
        {
            LogApplied(logger, integrationEvent.ProductId, integrationEvent.Version, result.CartsUpdated, integrationEvent.EventId);
        }
        else
        {
            LogSkipped(logger, integrationEvent.ProductId, integrationEvent.Version, integrationEvent.EventId);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Product {ProductId} version {Version} applied to {CartCount} cart(s) (event {EventId})")]
    private static partial void LogApplied(ILogger logger, int productId, int version, int cartCount, Guid eventId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Product {ProductId} version {Version} skipped: this or a newer version was already applied (event {EventId})")]
    private static partial void LogSkipped(ILogger logger, int productId, int version, Guid eventId);
}
