using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using CatalogService.Api.Hypermedia;
using CatalogService.Domain.Entities;

namespace CatalogService.Api.Contracts;

/// <summary>Body of POST and PUT on a product; PUT replaces every field.</summary>
public sealed record SaveProductRequest(
    [Required, StringLength(Product.NameMaxLength)] string Name,
    int CategoryId,
    [Range(typeof(decimal), "0", "9999999999999999.99")] decimal Price,
    [Range(1, int.MaxValue)] int Amount,
    string? Description = null,
    Uri? Image = null);

public sealed record ProductResponse(
    int Id,
    string Name,
    string? Description,
    Uri? Image,
    int CategoryId,
    decimal Price,
    int Amount,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<Link>? Links = null)
{
    public static ProductResponse From(Product product) =>
        new(product.Id, product.Name, product.Description, product.Image, product.CategoryId, product.Price, product.Amount);
}
