using CatalogService.Application.Abstractions;
using CatalogService.Application.Exceptions;
using CatalogService.Domain.Entities;
using CatalogService.Domain.Exceptions;

namespace CatalogService.Application.Services;

public sealed class CategoryService(ICategoryRepository categories) : ICategoryService
{
    public Task<Category?> GetAsync(int id, CancellationToken cancellationToken) =>
        categories.GetAsync(id, cancellationToken);

    public Task<IReadOnlyList<Category>> ListAsync(CancellationToken cancellationToken) =>
        categories.ListAsync(cancellationToken);

    public Task<PagedResult<Category>> ListAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        Paging.Validate(page, pageSize);
        return categories.ListAsync(page, pageSize, cancellationToken);
    }

    public async Task<Category> AddAsync(CategoryRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var category = new Category(request.Name, request.Image, request.ParentId);
        if (request.ParentId is { } parentId)
        {
            await EnsureValidParentAsync(categoryId: null, parentId, cancellationToken).ConfigureAwait(false);
        }

        await categories.AddAsync(category, cancellationToken).ConfigureAwait(false);
        return category;
    }

    public async Task<Category> UpdateAsync(int id, CategoryRequest request, int? expectedVersion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var category = await categories.GetAsync(id, cancellationToken).ConfigureAwait(false)
            ?? throw NotFoundException.For(nameof(Category), id);
        EnsureVersion(category, expectedVersion);

        // The parent chain is checked before the entity is touched so a rejected update leaves it unchanged.
        if (request.ParentId is { } parentId)
        {
            await EnsureValidParentAsync(id, parentId, cancellationToken).ConfigureAwait(false);
        }

        category.Update(request.Name, request.Image, request.ParentId);
        await categories.UpdateAsync(category, cancellationToken).ConfigureAwait(false);
        return category;
    }

    public async Task DeleteAsync(int id, int? expectedVersion, CancellationToken cancellationToken)
    {
        var category = await categories.GetAsync(id, cancellationToken).ConfigureAwait(false)
            ?? throw NotFoundException.For(nameof(Category), id);
        EnsureVersion(category, expectedVersion);

        if (await categories.HasChildrenAsync(id, cancellationToken).ConfigureAwait(false))
        {
            throw new ConflictException($"Category {id} has subcategories and cannot be deleted.");
        }

        await categories.DeleteWithProductsAsync(category, cancellationToken).ConfigureAwait(false);
    }

    private static void EnsureVersion(Category category, int? expectedVersion)
    {
        if (expectedVersion is { } expected && expected != category.Version)
        {
            throw PreconditionFailedException.For(nameof(Category), category.Id);
        }
    }

    private async Task EnsureValidParentAsync(int? categoryId, int parentId, CancellationToken cancellationToken)
    {
        var ancestor = await categories.GetAsync(parentId, cancellationToken).ConfigureAwait(false)
            ?? throw new ValidationFailedException($"Parent category {parentId} does not exist.");

        // Walk up the tree: the edited category must not appear among its new parent's ancestors.
        while (true)
        {
            if (ancestor.Id == categoryId)
            {
                throw new ConflictException("A category cannot be moved under itself or one of its descendants.");
            }

            if (ancestor.ParentId is not { } nextId)
            {
                return;
            }

            ancestor = await categories.GetAsync(nextId, cancellationToken).ConfigureAwait(false)
                ?? throw new ValidationFailedException($"Parent category {nextId} does not exist.");
        }
    }
}
