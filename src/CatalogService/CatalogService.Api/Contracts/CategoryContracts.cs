using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using CatalogService.Api.Hypermedia;
using CatalogService.Domain.Entities;

namespace CatalogService.Api.Contracts;

/// <summary>Body of POST and PUT on a category; PUT replaces every field.</summary>
public sealed record SaveCategoryRequest(
    [Required, StringLength(Category.NameMaxLength)] string Name,
    Uri? Image = null,
    int? ParentId = null);

public sealed record CategoryResponse(
    int Id,
    string Name,
    Uri? Image,
    int? ParentId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<Link>? Links = null)
{
    public static CategoryResponse From(Category category) =>
        new(category.Id, category.Name, category.Image, category.ParentId);
}
