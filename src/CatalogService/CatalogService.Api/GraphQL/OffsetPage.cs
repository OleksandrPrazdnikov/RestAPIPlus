using CatalogService.Application.Abstractions;
using HotChocolate.Resolvers;
using HotChocolate.Types.Pagination;
using Microsoft.EntityFrameworkCore;

namespace CatalogService.Api.GraphQL;

/// <summary>
/// Offset paging (<c>skip</c>/<c>take</c>) of an EF Core query, done here instead of by the paging middleware of
/// Hot Chocolate: that one counts with a blocking <c>Count()</c>; this one awaits <c>CountAsync</c> and only runs it when
/// the query selects <c>totalCount</c>.
/// </summary>
internal static class OffsetPage
{
    public static async Task<CollectionSegment<T>> ToPageAsync<T>(
        this IQueryable<T> query,
        IResolverContext resolver,
        CancellationToken cancellationToken)
    {
        var skip = resolver.ArgumentValue<int?>("skip") ?? 0;
        var take = resolver.ArgumentValue<int?>("take") ?? Paging.DefaultPageSize;
        if (skip < 0 || take is < 1 or > Paging.MaxPageSize)
        {
            throw new GraphQLException(ErrorBuilder.New()
                .SetMessage($"skip must be 0 or greater and take between 1 and {Paging.MaxPageSize}.")
                .SetCode(CatalogErrorCodes.ValidationFailed)
                .Build());
        }

        // Only the columns of the selected fields (plus those marked IsProjected) are read.
        var projected = query.Project(resolver);

        // One row more than asked for tells whether there is a next page without counting.
        var rows = await projected.Skip(skip).Take(take + 1).ToListAsync(cancellationToken);
        var hasNextPage = rows.Count > take;
        if (hasNextPage)
        {
            rows.RemoveAt(take);
        }

        var totalCount = resolver.IsSelected("totalCount") ? await query.CountAsync(cancellationToken) : 0;
        return new CollectionSegment<T>(rows, new CollectionSegmentInfo(hasNextPage, skip > 0), totalCount);
    }
}
