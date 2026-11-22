namespace CartService.Application.Abstractions;

/// <summary>A product as the catalog has it after a change; only what a cart line shows.</summary>
/// <param name="ProductId">Catalog id of the product, the id of the cart item.</param>
/// <param name="Version">Version of the product in the catalog; grows with every change.</param>
/// <param name="Name">New name.</param>
/// <param name="Price">New price.</param>
/// <param name="Image">New image, may be <see langword="null"/>.</param>
public sealed record ProductChange(int ProductId, int Version, string Name, decimal Price, Uri? Image);

/// <summary>What applying a <see cref="ProductChange"/> did.</summary>
/// <param name="Applied"><see langword="false"/> when the change was a duplicate or older than one already applied.</param>
/// <param name="CartsUpdated">Number of carts whose line changed.</param>
public sealed record ProductChangeResult(bool Applied, int CartsUpdated)
{
    public static ProductChangeResult Skipped { get; } = new(false, 0);
}

/// <summary>Keeps cart lines in line with the catalog when a product changes there.</summary>
public interface IProductChangeHandler
{
    /// <summary>
    /// Updates name, price and image of the product in every cart that holds it. Idempotent: applying the same or an
    /// older version again changes nothing, so it is safe with at-least-once delivery and out-of-order redeliveries.
    /// </summary>
    Task<ProductChangeResult> ApplyAsync(ProductChange change, CancellationToken cancellationToken);
}
