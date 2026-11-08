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

    Task<Product> AddAsync(ProductRequest request, CancellationToken cancellationToken);

    Task<Product> UpdateAsync(int id, ProductRequest request, CancellationToken cancellationToken);

    Task DeleteAsync(int id, CancellationToken cancellationToken);
}
