using System.Text.Json.Serialization;
using CatalogService.Api.Hypermedia;
using CatalogService.Application.Abstractions;

namespace CatalogService.Api.Contracts;

/// <summary>One page of a larger list.</summary>
/// <typeparam name="T">Type of the entries.</typeparam>
/// <param name="Items">Entries of this page.</param>
/// <param name="Page">Number of this page, starting at 1.</param>
/// <param name="PageSize">Entries per page.</param>
/// <param name="TotalCount">Entries on all pages.</param>
/// <param name="TotalPages">Number of pages.</param>
/// <param name="Links">Links to the first, previous, next and last page, and to what else can be done.</param>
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
