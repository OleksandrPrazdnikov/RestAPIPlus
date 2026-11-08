using CartService.Application.Abstractions;
using CartService.Domain.Entities;
using LiteDB;

namespace CartService.Infrastructure.Persistence;

/// <summary>
/// LiteDB stores a cart as one document, so a cart is read and written as a whole.
/// LiteDB is synchronous; the calls are quick local file operations, so they are not pushed to the thread pool.
/// </summary>
internal sealed class CartRepository(ILiteDatabase database) : ICartRepository
{
    public const string CollectionName = "carts";

    private ILiteCollection<CartDocument> Collection => database.GetCollection<CartDocument>(CollectionName);

    public Task<Cart?> GetAsync(string key, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Collection.FindById(key)?.ToCart());
    }

    public Task SaveAsync(Cart cart, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cart);

        cancellationToken.ThrowIfCancellationRequested();
        Collection.Upsert(CartDocument.From(cart));
        return Task.CompletedTask;
    }
}
