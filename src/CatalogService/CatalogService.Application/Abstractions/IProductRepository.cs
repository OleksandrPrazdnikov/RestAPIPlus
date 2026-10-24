using CatalogService.Domain.Entities;

namespace CatalogService.Application.Abstractions;

/// <summary>Persistence port for products. Implemented by the data-access layer; every write is committed immediately.</summary>
public interface IProductRepository
{
    Task<Product?> GetAsync(int id, CancellationToken cancellationToken);

    Task<IReadOnlyList<Product>> ListAsync(CancellationToken cancellationToken);

    Task AddAsync(Product product, CancellationToken cancellationToken);

    Task UpdateAsync(Product product, CancellationToken cancellationToken);

    Task DeleteAsync(Product product, CancellationToken cancellationToken);

    Task<bool> AnyInCategoryAsync(int categoryId, CancellationToken cancellationToken);
}
