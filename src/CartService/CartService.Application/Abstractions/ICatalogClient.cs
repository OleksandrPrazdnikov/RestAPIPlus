namespace CartService.Application.Abstractions;

/// <summary>A product as the catalog knows it: the source of truth for what an item is called and costs.</summary>
public sealed record CatalogProduct(int Id, string Name, decimal Price, Uri? Image);

/// <summary>Port to the Catalog Service. Optional: without it the cart trusts the item data sent by the client.</summary>
public interface ICatalogClient
{
    /// <summary>Returns the product, or <see langword="null"/> when the catalog has no product with this id.</summary>
    /// <exception cref="Exceptions.CatalogUnavailableException">The catalog could not be asked.</exception>
    Task<CatalogProduct?> GetProductAsync(int id, CancellationToken cancellationToken);
}
