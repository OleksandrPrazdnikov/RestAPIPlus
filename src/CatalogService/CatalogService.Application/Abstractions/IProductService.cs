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

    Task<IReadOnlyList<Product>> ListAsync(CancellationToken cancellationToken);

    Task<Product> AddAsync(ProductRequest request, CancellationToken cancellationToken);

    Task<Product> UpdateAsync(int id, ProductRequest request, CancellationToken cancellationToken);

    Task DeleteAsync(int id, CancellationToken cancellationToken);
}
