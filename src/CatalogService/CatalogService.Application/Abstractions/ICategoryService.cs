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

    /// <param name="id">Category to change.</param>
    /// <param name="request">The new data.</param>
    /// <param name="expectedVersion">
    /// The <see cref="Category.Version"/> the caller read, or <see langword="null"/> to change whatever is stored.
    /// A different stored version fails with <see cref="Exceptions.PreconditionFailedException"/>.
    /// </param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    Task<Category> UpdateAsync(int id, CategoryRequest request, int? expectedVersion, CancellationToken cancellationToken);

    /// <summary>Deletes a category together with its products. A category with subcategories cannot be deleted.</summary>
    /// <param name="id">Category to delete.</param>
    /// <param name="expectedVersion">The version the caller read, or <see langword="null"/> to delete whatever is stored.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    Task DeleteAsync(int id, int? expectedVersion, CancellationToken cancellationToken);
}
