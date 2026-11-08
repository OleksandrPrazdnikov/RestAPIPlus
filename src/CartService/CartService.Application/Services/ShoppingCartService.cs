using CartService.Application.Abstractions;
using CartService.Application.Exceptions;
using CartService.Domain.Entities;

namespace CartService.Application.Services;

public sealed class ShoppingCartService(ICartRepository carts) : ICartService
{
    public Task<Cart?> GetAsync(string key, CancellationToken cancellationToken) =>
        carts.GetAsync(key, cancellationToken);

    public async Task<CartItem> AddItemAsync(string key, CartItemRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var item = new CartItem(request.Id, request.Name, request.Image, request.Price, request.Quantity);
        var cart = await carts.GetAsync(key, cancellationToken).ConfigureAwait(false) ?? new Cart(key);

        var line = cart.AddItem(item);
        await carts.SaveAsync(cart, cancellationToken).ConfigureAwait(false);
        return line;
    }

    public async Task RemoveItemAsync(string key, int itemId, CancellationToken cancellationToken)
    {
        var cart = await carts.GetAsync(key, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException($"Cart '{key}' was not found.");

        if (!cart.RemoveItem(itemId))
        {
            throw new NotFoundException($"Item {itemId} is not in cart '{key}'.");
        }

        await carts.SaveAsync(cart, cancellationToken).ConfigureAwait(false);
    }
}
