using CartService.Domain.Entities;

namespace CartService.Application.Abstractions;

/// <summary>Persistence port for carts. Implemented by the data-access layer; every write is committed immediately.</summary>
public interface ICartRepository
{
    Task<Cart?> GetAsync(string key, CancellationToken cancellationToken);

    /// <summary>Stores the cart, creating it when the key is new and replacing it otherwise.</summary>
    Task SaveAsync(Cart cart, CancellationToken cancellationToken);
}
