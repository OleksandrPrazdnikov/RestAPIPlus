using CartService.Domain.Entities;

namespace CartService.Application.Abstractions;

public sealed record CartItemRequest(int Id, string Name, decimal Price, int Quantity, Uri? Image = null);

public interface ICartService
{
    /// <summary>Returns the cart, or <see langword="null"/> when there is no cart for the key.</summary>
    Task<Cart?> GetAsync(string key, CancellationToken cancellationToken);

    /// <summary>Adds the item to the cart and creates the cart when the key is new. Returns the resulting cart line.</summary>
    Task<CartItem> AddItemAsync(string key, CartItemRequest request, CancellationToken cancellationToken);

    /// <summary>Removes the item from the cart; the cart itself stays, even when it becomes empty.</summary>
    Task RemoveItemAsync(string key, int itemId, CancellationToken cancellationToken);
}
