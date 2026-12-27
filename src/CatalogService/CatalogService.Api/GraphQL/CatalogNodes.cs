using System.Linq.Expressions;
using CatalogService.Domain.Entities;

namespace CatalogService.Api.GraphQL;

/// <summary>
/// A category as the GraphQL API returns it. A plain class with settable properties, so that projections
/// (<c>[UseProjection]</c>) can build it with only the columns a query selects.
/// </summary>
public sealed class CategoryNode
{
    /// <summary>Maps the stored category; EF Core translates it into the SELECT list.</summary>
    public static readonly Expression<Func<Category, CategoryNode>> Projection = c => new CategoryNode
    {
        Id = c.Id,
        Name = c.Name,
        Image = c.Image,
        ParentId = c.ParentId,
        Version = c.Version,
    };

    private static readonly Func<Category, CategoryNode> Map = Projection.Compile();

    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public Uri? Image { get; set; }

    public int? ParentId { get; set; }

    public int Version { get; set; }

    public static CategoryNode From(Category category) => Map(category);
}

/// <summary>A product as the GraphQL API returns it; its category is resolved by <see cref="CategoryByIdDataLoader"/>.</summary>
public sealed class ProductNode
{
    /// <summary>Maps the stored product; EF Core translates it into the SELECT list.</summary>
    public static readonly Expression<Func<Product, ProductNode>> Projection = p => new ProductNode
    {
        Id = p.Id,
        Name = p.Name,
        Description = p.Description,
        Image = p.Image,
        CategoryId = p.CategoryId,
        Price = p.Price,
        Amount = p.Amount,
        Version = p.Version,
    };

    private static readonly Func<Product, ProductNode> Map = Projection.Compile();

    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public Uri? Image { get; set; }

    public int CategoryId { get; set; }

    public decimal Price { get; set; }

    public int Amount { get; set; }

    public int Version { get; set; }

    public static ProductNode From(Product product) => Map(product);
}
