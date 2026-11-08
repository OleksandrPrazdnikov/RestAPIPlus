using CatalogService.Domain.Entities;

namespace CatalogService.Application.Abstractions;

public sealed record CategoryRequest(string Name, Uri? Image = null, int? ParentId = null);

public interface ICategoryService
{
    /// <summary>Returns the category, or <see langword="null"/> when it does not exist.</summary>
    Task<Category?> GetAsync(int id, CancellationToken cancellationToken);

    Task<IReadOnlyList<Category>> ListAsync(CancellationToken cancellationToken);

    Task<PagedResult<Category>> ListAsync(int page, int pageSize, CancellationToken cancellationToken);

    Task<Category> AddAsync(CategoryRequest request, CancellationToken cancellationToken);

    Task<Category> UpdateAsync(int id, CategoryRequest request, CancellationToken cancellationToken);

    /// <summary>Deletes a category together with its products. A category with subcategories cannot be deleted.</summary>
    Task DeleteAsync(int id, CancellationToken cancellationToken);
}
