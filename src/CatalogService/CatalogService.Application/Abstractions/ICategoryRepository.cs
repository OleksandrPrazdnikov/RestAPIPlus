using CatalogService.Domain.Entities;

namespace CatalogService.Application.Abstractions;

/// <summary>Persistence port for categories. Implemented by the data-access layer; every write is committed immediately.</summary>
public interface ICategoryRepository
{
    Task<Category?> GetAsync(int id, CancellationToken cancellationToken);

    Task<IReadOnlyList<Category>> ListAsync(CancellationToken cancellationToken);

    Task<PagedResult<Category>> ListAsync(int page, int pageSize, CancellationToken cancellationToken);

    Task AddAsync(Category category, CancellationToken cancellationToken);

    Task UpdateAsync(Category category, CancellationToken cancellationToken);

    Task DeleteAsync(Category category, CancellationToken cancellationToken);

    /// <summary>Removes the category together with its products in one transaction.</summary>
    Task DeleteWithProductsAsync(Category category, CancellationToken cancellationToken);

    Task<bool> HasChildrenAsync(int id, CancellationToken cancellationToken);
}
