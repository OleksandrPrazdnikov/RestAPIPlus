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

    // LiteDB is an embedded database owned by this process, so a process-wide lock makes read-modify-write atomic.
    // A store shared between several instances would need its own compare-and-swap instead.
    private readonly object _gate = new();

    private ILiteCollection<CartDocument> Collection => database.GetCollection<CartDocument>(CollectionName);

    public Task<Cart?> GetAsync(string key, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Collection.FindById(key)?.ToCart());
    }

    public Task UpdateAsync(string key, Func<Cart?, Cart> change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);

        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var updated = change(Collection.FindById(key)?.ToCart());
            if (!string.Equals(updated.Key, key, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("An update cannot change the key of a cart.");
            }

            Collection.Upsert(CartDocument.From(updated));
        }

        return Task.CompletedTask;
    }
}
