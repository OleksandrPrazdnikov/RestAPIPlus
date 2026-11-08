using System.Text.Json.Serialization;
using CatalogService.Api.Hypermedia;
using CatalogService.Application.Abstractions;

namespace CatalogService.Api.Contracts;

public sealed record PagedResponse<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<Link>? Links = null);

public static class PagedResultExtensions
{
    public static PagedResponse<TItem> ToResponse<TSource, TItem>(
        this PagedResult<TSource> page,
        Func<TSource, TItem> map,
        IReadOnlyList<Link> links) =>
        new(page.Items.Select(map).ToList(), page.Page, page.PageSize, page.TotalCount, page.TotalPages, links);
}
