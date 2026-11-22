using CartService.Application.Abstractions;

namespace CartService.Application.Services;

/// <summary>
/// Applies catalog changes to the carts. The version check lives in the repository, in the same atomic step as the
/// cart updates, so two deliveries of one event (or an old event after a newer one) can never both win.
/// </summary>
public sealed class ProductChangeHandler(ICartRepository carts) : IProductChangeHandler
{
    public async Task<ProductChangeResult> ApplyAsync(ProductChange change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);

        var updated = await carts.UpdateCartsWithItemAsync(
            change.ProductId,
            change.Version,
            cart => cart.UpdateItem(change.ProductId, change.Name, change.Price, change.Image),
            cancellationToken).ConfigureAwait(false);

        return updated is { } count ? new ProductChangeResult(true, count) : ProductChangeResult.Skipped;
    }
}
