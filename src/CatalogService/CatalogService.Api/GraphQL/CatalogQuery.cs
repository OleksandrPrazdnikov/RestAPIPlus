using CatalogService.Application.Abstractions;
using CatalogService.Infrastructure.Persistence;
using HotChocolate.Authorization;
using HotChocolate.Resolvers;
using HotChocolate.Types.Pagination;
using Microsoft.EntityFrameworkCore;

namespace CatalogService.Api.GraphQL;

/// <summary>
/// Reading the catalog: any valid access token, whatever its roles (as GET in the REST API).
/// Each list is one EF Core query: the category filter, the order, the projection to the selected fields and the page
/// (OFFSET/FETCH) all go to SQL Server, plus a COUNT only when totalCount is asked for.
/// </summary>
public sealed class CatalogQuery
{
    /// <summary>Categories ordered by name, one page at a time.</summary>
    /// <param name="context">A context of its own, created for this field.</param>
    /// <param name="resolver">The field being resolved: its paging arguments and the selected fields.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    [Authorize]
    [UseOffsetPaging(MaxPageSize = Paging.MaxPageSize, DefaultPageSize = Paging.DefaultPageSize, IncludeTotalCount = true)]
    [UseProjection]
    public Task<CollectionSegment<CategoryNode>> GetCategoriesAsync(
        CatalogDbContext context,
        IResolverContext resolver,
        CancellationToken cancellationToken) =>
        context.Categories.AsNoTracking()
            .OrderBy(c => c.Name).ThenBy(c => c.Id)
            .Select(CategoryNode.Projection)
            .ToPageAsync(resolver, cancellationToken);

    /// <summary>Products ordered by name, one page at a time, optionally only those of one category.</summary>
    /// <param name="categoryId">Return only the products of this category.</param>
    /// <param name="context">A context of its own, created for this field.</param>
    /// <param name="resolver">The field being resolved: its paging arguments and the selected fields.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    [Authorize]
    [UseOffsetPaging(MaxPageSize = Paging.MaxPageSize, DefaultPageSize = Paging.DefaultPageSize, IncludeTotalCount = true)]
    [UseProjection]
    public Task<CollectionSegment<ProductNode>> GetProductsAsync(
        int? categoryId,
        CatalogDbContext context,
        IResolverContext resolver,
        CancellationToken cancellationToken)
    {
        var products = context.Products.AsNoTracking();
        if (categoryId is { } id)
        {
            products = products.Where(p => p.CategoryId == id);
        }

        return products
            .OrderBy(p => p.Name).ThenBy(p => p.Id)
            .Select(ProductNode.Projection)
            .ToPageAsync(resolver, cancellationToken);
    }
}
