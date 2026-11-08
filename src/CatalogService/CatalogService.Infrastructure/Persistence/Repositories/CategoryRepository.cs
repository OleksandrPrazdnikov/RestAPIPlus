using CatalogService.Application.Abstractions;
using CatalogService.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace CatalogService.Infrastructure.Persistence.Repositories;

public sealed class CategoryRepository(CatalogDbContext context) : ICategoryRepository
{
    public Task<Category?> GetAsync(int id, CancellationToken cancellationToken) =>
        context.Categories.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Category>> ListAsync(CancellationToken cancellationToken) =>
        await context.Categories.AsNoTracking().OrderBy(c => c.Name).ThenBy(c => c.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<PagedResult<Category>> ListAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        var total = await context.Categories.CountAsync(cancellationToken).ConfigureAwait(false);
        var items = await context.Categories.AsNoTracking().OrderBy(c => c.Name).ThenBy(c => c.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new PagedResult<Category>(items, page, pageSize, total);
    }

    public async Task AddAsync(Category category, CancellationToken cancellationToken)
    {
        context.Categories.Add(category);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdateAsync(Category category, CancellationToken cancellationToken)
    {
        context.Categories.Update(category);
        await context.SaveChangesOrConflictAsync(nameof(Category), cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(Category category, CancellationToken cancellationToken)
    {
        context.Categories.Remove(category);
        await context.SaveChangesOrConflictAsync(nameof(Category), cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteWithProductsAsync(Category category, CancellationToken cancellationToken)
    {
        var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            await context.Products.Where(p => p.CategoryId == category.Id)
                .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            context.Categories.Remove(category);
            await context.SaveChangesOrConflictAsync(nameof(Category), cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public Task<bool> HasChildrenAsync(int id, CancellationToken cancellationToken) =>
        context.Categories.AnyAsync(c => c.ParentId == id, cancellationToken);
}
