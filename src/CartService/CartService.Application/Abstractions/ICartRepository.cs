using CartService.Domain.Entities;

namespace CartService.Application.Abstractions;

/// <summary>Persistence port for carts. Implemented by the data-access layer; every write is committed immediately.</summary>
public interface ICartRepository
{
    Task<Cart?> GetAsync(string key, CancellationToken cancellationToken);

    /// <summary>
    /// Changes a cart as one atomic read-modify-write: no other update of the same cart can run between the moment
    /// <paramref name="change"/> sees the stored cart and the moment its result is stored, so concurrent updates never overwrite each other.
    /// </summary>
    /// <param name="key">Key of the cart.</param>
    /// <param name="change">
    /// Receives the stored cart, or <see langword="null"/> when there is none, and returns the cart to store.
    /// If it throws, nothing is stored and the exception reaches the caller. An implementation may call it more than once
    /// (for example when it retries after a conflict), so it must not have side effects other than on the cart it is given.
    /// </param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    Task UpdateAsync(string key, Func<Cart?, Cart> change, CancellationToken cancellationToken);

    /// <summary>
    /// Applies version <paramref name="productVersion"/> of a catalog product to every cart that holds it, as one atomic step:
    /// either all those carts are changed and the version is remembered, or nothing is.
    /// </summary>
    /// <param name="itemId">Catalog id of the product, which is the id of the cart item.</param>
    /// <param name="productVersion">
    /// Version of the product in the catalog. When this version or a newer one was already applied, nothing is changed
    /// and <see langword="null"/> is returned: the call is a duplicate or arrived after a newer change.
    /// </param>
    /// <param name="change">Changes one cart that holds the item; returns <see langword="false"/> when the cart stays as it is.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>Number of carts that changed, or <see langword="null"/> when the version was not newer than the applied one.</returns>
    Task<int?> UpdateCartsWithItemAsync(int itemId, int productVersion, Func<Cart, bool> change, CancellationToken cancellationToken);
}
