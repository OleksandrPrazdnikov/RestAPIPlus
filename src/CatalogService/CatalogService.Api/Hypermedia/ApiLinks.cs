using CatalogService.Api.Contracts;

namespace CatalogService.Api.Hypermedia;

/// <summary>Builds the links of one API version, so a client that follows links stays on the version it started with.</summary>
public sealed class ApiLinks(int majorVersion)
{
    private string Root => $"/api/v{majorVersion}";

    public string Document => $"/openapi/v{majorVersion}.json";

    public string Categories(int? page = null, int? pageSize = null) =>
        $"{Root}/categories{PageQuery(page, pageSize)}";

    public string Category(int id) => $"{Root}/categories/{id}";

    public string Products(int? categoryId = null, int? page = null, int? pageSize = null)
    {
        var query = new List<string>();
        if (categoryId is { } category)
        {
            query.Add($"categoryId={category}");
        }

        if (page is { } p)
        {
            query.Add($"page={p}");
        }

        if (pageSize is { } size)
        {
            query.Add($"pageSize={size}");
        }

        return query.Count == 0 ? $"{Root}/products" : $"{Root}/products?{string.Join('&', query)}";
    }

    public string Product(int id) => $"{Root}/products/{id}";

    public string ProductProperties(int id) => $"{Root}/products/{id}/properties";

    public Link[] ForRoot() =>
    [
        new("self", Root),
        new("categories", Categories()),
        new("products", Products()),
        new("describedby", Document),
    ];

    public Link[] ForCategory(CategoryResponse category)
    {
        var links = new List<Link>
        {
            new("self", Category(category.Id)),
            new("update", Category(category.Id), "PUT"),
            new("delete", Category(category.Id), "DELETE"),
            new("products", Products(categoryId: category.Id)),
            new("categories", Categories()),
        };

        if (category.ParentId is { } parentId)
        {
            links.Add(new Link("parent", Category(parentId)));
        }

        return [.. links];
    }

    public Link[] ForProduct(ProductResponse product) =>
    [
        new("self", Product(product.Id)),
        new("update", Product(product.Id), "PUT"),
        new("delete", Product(product.Id), "DELETE"),
        new("properties", ProductProperties(product.Id)),
        new("category", Category(product.CategoryId)),
        new("products", Products()),
    ];

    public Link[] ForProductPage(int? categoryId, int page, int pageSize, int totalPages) =>
        [.. PageLinks(p => Products(categoryId, p, pageSize), page, totalPages), new Link("create", Products(), "POST")];

    public Link[] ForCategoryPage(int page, int pageSize, int totalPages) =>
        [.. PageLinks(p => Categories(p, pageSize), page, totalPages), new Link("create", Categories(), "POST")];

    private static List<Link> PageLinks(Func<int, string> href, int page, int totalPages)
    {
        var links = new List<Link> { new("self", href(page)), new("first", href(1)) };
        if (page > 1)
        {
            links.Add(new Link("prev", href(page - 1)));
        }

        if (page < totalPages)
        {
            links.Add(new Link("next", href(page + 1)));
        }

        links.Add(new Link("last", href(Math.Max(totalPages, 1))));
        return links;
    }

    private static string PageQuery(int? page, int? pageSize) =>
        (page, pageSize) switch
        {
            (null, null) => string.Empty,
            (var p, null) => $"?page={p}",
            (null, var s) => $"?pageSize={s}",
            var (p, s) => $"?page={p}&pageSize={s}",
        };
}
