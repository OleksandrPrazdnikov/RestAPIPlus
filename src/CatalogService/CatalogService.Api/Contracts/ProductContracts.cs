using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using CatalogService.Api.Hypermedia;
using CatalogService.Domain.Entities;

namespace CatalogService.Api.Contracts;

/// <summary>Body of POST and PUT on a product; PUT replaces every field. Value-type fields must be present in the JSON body (no silent 0).</summary>
/// <param name="Name">Name, at most 50 characters.</param>
/// <param name="CategoryId">Id of the category the product belongs to; it must exist.</param>
/// <param name="Price">Price with at most two decimal places, not negative.</param>
/// <param name="Amount">Number of units, a positive number.</param>
/// <param name="Description">Optional description; it may contain HTML and is stored as sent, so whoever renders it must sanitize it.</param>
/// <param name="Image">Optional absolute http or https URL of the picture.</param>
public sealed record SaveProductRequest(
    [Required, StringLength(Product.NameMaxLength)] string Name,
    [property: JsonRequired] int CategoryId,
    [property: JsonRequired][Range(typeof(decimal), "0", "9999999999999999.99")] decimal Price,
    [property: JsonRequired][Range(1, int.MaxValue)] int Amount,
    string? Description = null,
    Uri? Image = null);

/// <summary>A product.</summary>
/// <param name="Id">Identifier of the product.</param>
/// <param name="Name">Name.</param>
/// <param name="Description">Description, possibly HTML.</param>
/// <param name="Image">URL of the picture, if there is one.</param>
/// <param name="CategoryId">Id of the category the product belongs to.</param>
/// <param name="Price">Price.</param>
/// <param name="Amount">Number of units.</param>
/// <param name="Links">What can be done next (only on the endpoints that serve hypermedia).</param>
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
