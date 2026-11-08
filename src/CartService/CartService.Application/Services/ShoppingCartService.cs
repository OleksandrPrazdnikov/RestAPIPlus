using CartService.Application.Abstractions;
using CartService.Application.Exceptions;
using CartService.Domain.Entities;
using CartService.Domain.Exceptions;

namespace CartService.Application.Services;

/// <param name="carts">Where carts are stored.</param>
/// <param name="catalog">
/// When present, the catalog decides what an item is called and costs and unknown products are rejected;
/// when absent, the data sent by the client is trusted.
/// </param>
public sealed class ShoppingCartService(ICartRepository carts, ICatalogClient? catalog = null) : ICartService
{
    public Task<Cart?> GetAsync(string key, CancellationToken cancellationToken) =>
        carts.GetAsync(key, cancellationToken);

    public async Task<CartItem> AddItemAsync(string key, CartItemRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var item = await CreateItemAsync(request, cancellationToken).ConfigureAwait(false);

        CartItem? line = null;
        await carts.UpdateAsync(
            key,
            cart =>
            {
                cart ??= new Cart(key);
                line = cart.AddItem(item);
                return cart;
            },
            cancellationToken).ConfigureAwait(false);
        return line!;
    }

    public Task RemoveItemAsync(string key, int itemId, CancellationToken cancellationToken) =>
        carts.UpdateAsync(
            key,
            cart =>
            {
                if (cart is null)
                {
                    throw new NotFoundException($"Cart '{key}' was not found.");
                }

                if (!cart.RemoveItem(itemId))
                {
                    throw new NotFoundException($"Item {itemId} is not in cart '{key}'.");
                }

                return cart;
            },
            cancellationToken);

    private async Task<CartItem> CreateItemAsync(CartItemRequest request, CancellationToken cancellationToken)
    {
        // The request is validated first, so a malformed one never costs a call to the catalog.
        var requested = new CartItem(request.Id, request.Name, request.Image, request.Price, request.Quantity);
        if (catalog is null)
        {
            return requested;
        }

        var product = await catalog.GetProductAsync(request.Id, cancellationToken).ConfigureAwait(false)
            ?? throw new ValidationFailedException($"Product {request.Id} does not exist in the catalog.");
        return new CartItem(product.Id, product.Name, product.Image, product.Price, request.Quantity);
    }
}
