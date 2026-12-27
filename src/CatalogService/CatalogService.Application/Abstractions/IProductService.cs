using CatalogService.Domain.Entities;

namespace CatalogService.Application.Abstractions;

public sealed record ProductRequest(
    string Name,
    int CategoryId,
    decimal Price,
    int Amount,
    string? Description = null,
    Uri? Image = null);

public interface IProductService
{
    /// <summary>Returns the product, or <see langword="null"/> when it does not exist.</summary>
    Task<Product?> GetAsync(int id, CancellationToken cancellationToken);

    /// <summary>Returns one page of products ordered by name, optionally limited to one category.</summary>
    Task<PagedResult<Product>> ListAsync(int? categoryId, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the properties of the product as key/value pairs (brand, model, ...),
    /// or <see langword="null"/> when the product does not exist.
    /// </summary>
    Task<IReadOnlyDictionary<string, string>?> GetPropertiesAsync(int id, CancellationToken cancellationToken);

    Task<Product> AddAsync(ProductRequest request, CancellationToken cancellationToken);

    /// <param name="id">Product to change.</param>
    /// <param name="request">The new data.</param>
    /// <param name="expectedVersion">
    /// The <see cref="Product.Version"/> the caller read, or <see langword="null"/> to change whatever is stored.
    /// A different stored version fails with <see cref="Exceptions.PreconditionFailedException"/>.
    /// </param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    Task<Product> UpdateAsync(int id, ProductRequest request, int? expectedVersion, CancellationToken cancellationToken);

    /// <param name="id">Product to delete.</param>
    /// <param name="expectedVersion">The version the caller read, or <see langword="null"/> to delete whatever is stored.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    Task DeleteAsync(int id, int? expectedVersion, CancellationToken cancellationToken);
}
