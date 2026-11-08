using CatalogService.Domain.Entities;

namespace CatalogService.Application.Abstractions;

/// <summary>Persistence port for products. Implemented by the data-access layer; every write is committed immediately.</summary>
public interface IProductRepository
{
    Task<Product?> GetAsync(int id, CancellationToken cancellationToken);

    /// <summary>Returns one page ordered by name; <paramref name="categoryId"/> limits the result to a single category.</summary>
    Task<PagedResult<Product>> ListAsync(int? categoryId, int page, int pageSize, CancellationToken cancellationToken);

    Task AddAsync(Product product, CancellationToken cancellationToken);

    Task UpdateAsync(Product product, CancellationToken cancellationToken);

    Task DeleteAsync(Product product, CancellationToken cancellationToken);
}
