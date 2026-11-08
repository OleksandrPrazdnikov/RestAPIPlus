using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using CatalogService.Api.Hypermedia;
using CatalogService.Domain.Entities;

namespace CatalogService.Api.Contracts;

/// <summary>Body of POST and PUT on a category; PUT replaces every field.</summary>
/// <param name="Name">Plain-text name, at most 50 characters.</param>
/// <param name="Image">Optional absolute http or https URL of the picture.</param>
/// <param name="ParentId">Optional id of the parent category; leave empty for a top-level category.</param>
public sealed record SaveCategoryRequest(
    [Required, StringLength(Category.NameMaxLength)] string Name,
    Uri? Image = null,
    int? ParentId = null);

/// <summary>A category.</summary>
/// <param name="Id">Identifier of the category.</param>
/// <param name="Name">Plain-text name.</param>
/// <param name="Image">URL of the picture, if there is one.</param>
/// <param name="ParentId">Id of the parent category, empty for a top-level category.</param>
/// <param name="Links">What can be done next (only on the endpoints that serve hypermedia).</param>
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
