using CatalogService.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CatalogService.Api.GraphQL;

/// <summary>
/// Collects the category ids every product of a request asks for and loads them with one query
/// (<c>WHERE Id IN (...)</c>), instead of one query per product (the 1+N problem). Each id is loaded once per request.
/// </summary>
public sealed class CategoryByIdDataLoader(
    IDbContextFactory<CatalogDbContext> contexts,
    IBatchScheduler batchScheduler,
    DataLoaderOptions options)
    : BatchDataLoader<int, CategoryNode>(batchScheduler, options)
{
    protected override async Task<IReadOnlyDictionary<int, CategoryNode>> LoadBatchAsync(
        IReadOnlyList<int> keys,
        CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return await context.Categories.AsNoTracking()
            .Where(c => keys.Contains(c.Id))
            .Select(CategoryNode.Projection)
            .ToDictionaryAsync(c => c.Id, cancellationToken);
    }
}
