using CartService.Application.Abstractions;
using CartService.Domain.Entities;
using LiteDB;

namespace CartService.Infrastructure.Persistence;

/// <summary>
/// LiteDB stores a cart as one document, so a cart is read and written as a whole.
/// LiteDB is synchronous; the calls are quick local file operations, so they are not pushed to the thread pool.
/// </summary>
internal sealed class CartRepository : ICartRepository
{
    public const string CollectionName = "carts";

    /// <summary>Last catalog version applied per product; makes catalog events idempotent.</summary>
    public const string ProductVersionsCollectionName = "catalog_product_versions";

    private const string ItemIdsIndex = "ItemIds";

    // LiteDB is an embedded database owned by this process, so a process-wide lock makes read-modify-write atomic.
    // A store shared between several instances would need its own compare-and-swap instead.
    private readonly object _gate = new();

    private readonly ILiteDatabase _database;

    public CartRepository(ILiteDatabase database)
    {
        _database = database;

        // Multikey index: finds every cart that holds a product without scanning all carts.
        Collection.EnsureIndex(ItemIdsIndex, "$.Items[*].ItemId");
    }

    private ILiteCollection<CartDocument> Collection => _database.GetCollection<CartDocument>(CollectionName);

    private ILiteCollection<ProductVersionDocument> ProductVersions =>
        _database.GetCollection<ProductVersionDocument>(ProductVersionsCollectionName);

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

    public Task<int?> UpdateCartsWithItemAsync(int itemId, int productVersion, Func<Cart, bool> change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);

        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            // LiteDB transactions belong to the calling thread; the lock keeps the whole step on this thread.
            if (!_database.BeginTrans())
            {
                throw new InvalidOperationException("A LiteDB transaction is already open on this thread.");
            }

            try
            {
                var applied = ProductVersions.FindById(itemId);
                if (applied is not null && applied.Version >= productVersion)
                {
                    _database.Rollback();
                    return Task.FromResult<int?>(null);
                }

                var changed = 0;
                var holders = Collection.Find(BsonExpression.Create("$.Items[*].ItemId ANY = @0", new BsonValue(itemId))).ToList();
                foreach (var document in holders)
                {
                    var cart = document.ToCart();
                    if (change(cart))
                    {
                        Collection.Update(CartDocument.From(cart));
                        changed++;
                    }
                }

                ProductVersions.Upsert(new ProductVersionDocument { ProductId = itemId, Version = productVersion });
                _database.Commit();
                return Task.FromResult<int?>(changed);
            }
            catch
            {
                _database.Rollback();
                throw;
            }
        }
    }
}
