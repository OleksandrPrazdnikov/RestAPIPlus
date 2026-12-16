using CartService.Application.Abstractions;
using CartService.Domain.Entities;
using MongoDB.Driver;

namespace CartService.Infrastructure.Persistence;

/// <summary>
/// MongoDB stores a cart as one document, so a cart is read and written as a whole. Several instances of the service can
/// share the database: a single cart is protected by its <see cref="CartDocument.Revision"/> (compare-and-swap),
/// a change of many carts by a transaction, which needs MongoDB to run as a replica set.
/// </summary>
internal sealed class CartRepository(IMongoDatabase database) : ICartRepository
{
    public const string CollectionName = "carts";

    /// <summary>Last catalog version applied per product; makes catalog events idempotent.</summary>
    public const string ProductVersionsCollectionName = "catalog_product_versions";

    private const int MaxRetryDelayMilliseconds = 50;

    private static readonly TransactionOptions TransactionOptions =
        new(ReadConcern.Snapshot, ReadPreference.Primary, WriteConcern.WMajority);

    private readonly IMongoCollection<CartDocument> _carts = database.GetCollection<CartDocument>(CollectionName);

    private readonly IMongoCollection<ProductVersionDocument> _productVersions =
        database.GetCollection<ProductVersionDocument>(ProductVersionsCollectionName);

    private volatile bool _indexCreated;

    public async Task<Cart?> GetAsync(string key, CancellationToken cancellationToken) =>
        (await FindAsync(key, cancellationToken).ConfigureAwait(false))?.ToCart();

    public async Task UpdateAsync(string key, Func<Cart?, Cart> change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);

        // Every lost race means that another writer succeeded, so the loop always makes progress.
        while (!await TryUpdateAsync(key, change, cancellationToken).ConfigureAwait(false))
        {
            await Task.Delay(Random.Shared.Next(1, MaxRetryDelayMilliseconds), cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<int?> UpdateCartsWithItemAsync(int itemId, int productVersion, Func<Cart, bool> change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);

        await EnsureIndexAsync(cancellationToken).ConfigureAwait(false);

        using var session = await database.Client.StartSessionAsync(cancellationToken: cancellationToken).ConfigureAwait(false);

        // Runs the step again when it conflicts with another write; any other exception rolls everything back.
        return await session.WithTransactionAsync(
            (transaction, ct) => ApplyProductVersionAsync(transaction, itemId, productVersion, change, ct),
            TransactionOptions,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<CartDocument?> FindAsync(string key, CancellationToken cancellationToken) =>
        await _carts.Find(c => c.Key == key).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);

    /// <summary>One read-modify-write; <see langword="false"/> when another writer changed the cart in between.</summary>
    private async Task<bool> TryUpdateAsync(string key, Func<Cart?, Cart> change, CancellationToken cancellationToken)
    {
        var stored = await FindAsync(key, cancellationToken).ConfigureAwait(false);
        var updated = change(stored?.ToCart());
        if (!string.Equals(updated.Key, key, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("An update cannot change the key of a cart.");
        }

        if (stored is not null)
        {
            var result = await _carts.ReplaceOneAsync(
                c => c.Key == key && c.Revision == stored.Revision,
                CartDocument.From(updated, stored.Revision + 1),
                cancellationToken: cancellationToken).ConfigureAwait(false);
            return result.MatchedCount == 1;
        }

        try
        {
            await _carts.InsertOneAsync(CartDocument.From(updated, revision: 1), options: null, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return false;
        }
    }

    private async Task<int?> ApplyProductVersionAsync(
        IClientSessionHandle transaction,
        int itemId,
        int productVersion,
        Func<Cart, bool> change,
        CancellationToken cancellationToken)
    {
        var applied = await _productVersions.Find(transaction, v => v.ProductId == itemId)
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (applied is not null && applied.Version >= productVersion)
        {
            return null;
        }

        var changed = 0;
        var holders = await _carts.Find(transaction, c => c.Items.Any(i => i.ItemId == itemId))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var document in holders)
        {
            var cart = document.ToCart();
            if (change(cart))
            {
                await _carts.ReplaceOneAsync(
                    transaction,
                    c => c.Key == document.Key,
                    CartDocument.From(cart, document.Revision + 1),
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                changed++;
            }
        }

        await _productVersions.ReplaceOneAsync(
            transaction,
            v => v.ProductId == itemId,
            new ProductVersionDocument { ProductId = itemId, Version = productVersion },
            new ReplaceOptions { IsUpsert = true },
            cancellationToken).ConfigureAwait(false);
        return changed;
    }

    /// <summary>Multikey index: finds every cart that holds a product without scanning all carts. Creating it again does nothing.</summary>
    private async Task EnsureIndexAsync(CancellationToken cancellationToken)
    {
        if (_indexCreated)
        {
            return;
        }

        var index = new CreateIndexModel<CartDocument>(
            Builders<CartDocument>.IndexKeys.Ascending($"{nameof(CartDocument.Items)}.{nameof(CartItemDocument.ItemId)}"));
        await _carts.Indexes.CreateOneAsync(index, cancellationToken: cancellationToken).ConfigureAwait(false);
        _indexCreated = true;
    }
}
