using System.ComponentModel.DataAnnotations;
using ApiCommon;
using Asp.Versioning;
using CatalogService.Api.Caching;
using CatalogService.Api.Contracts;
using CatalogService.Application.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;

namespace CatalogService.Api.Controllers;

[ApiVersion("1.0")]
[ApiVersion("2.0")]
[Route("api/v{version:apiVersion}/categories")]
public sealed class CategoriesController(ICategoryService categories) : CatalogControllerBase
{
    /// <summary>Lists every category ordered by name.</summary>
    /// <remarks>Cached for one minute; a change of the catalog shows up at once.</remarks>
    [HttpGet]
    [MapToApiVersion("1.0")]
    [OutputCache(PolicyName = CatalogListCachePolicy.Name)]
    [ResponseCache(Duration = 60, Location = ResponseCacheLocation.Client)]
    [ProducesResponseType<IReadOnlyList<CategoryResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<CategoryResponse>>> List(CancellationToken cancellationToken)
    {
        var result = await categories.ListAsync(cancellationToken);
        return Ok(result.Select(CategoryResponse.From).ToList());
    }

    /// <summary>Lists categories ordered by name, one page at a time. The response carries links to the neighbouring pages.</summary>
    /// <param name="page">Page number, starting at 1.</param>
    /// <param name="pageSize">Categories per page.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <remarks>Cached for one minute per page; a change of the catalog shows up at once.</remarks>
    [HttpGet]
    [MapToApiVersion("2.0")]
    [OutputCache(PolicyName = CatalogListCachePolicy.Name)]
    [ResponseCache(Duration = 60, Location = ResponseCacheLocation.Client)]
    [ProducesResponseType<PagedResponse<CategoryResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResponse<CategoryResponse>>> ListPaged(
        [FromQuery, Range(1, int.MaxValue)] int page = 1,
        [FromQuery, Range(1, Paging.MaxPageSize)] int pageSize = Paging.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var result = await categories.ListAsync(page, pageSize, cancellationToken);
        return Ok(result.ToResponse(
            CategoryResponse.From,
            Links.ForCategoryPage(result.Page, result.PageSize, result.TotalPages)));
    }

    /// <summary>Gets a category together with the links to what can be done with it (Richardson level 3).</summary>
    /// <remarks>The <c>ETag</c> response header is the version of the category; send it back as <c>If-Match</c> when changing or deleting it.</remarks>
    [HttpGet("{id:int}")]
    [ProducesResponseType<CategoryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CategoryResponse>> Get(int id, CancellationToken cancellationToken)
    {
        var category = await categories.GetAsync(id, cancellationToken);
        if (category is null)
        {
            return Problem(statusCode: StatusCodes.Status404NotFound, title: "Resource not found", detail: $"Category {id} was not found.");
        }

        var response = CategoryResponse.From(category);
        SetETag(category.Version);
        return response with { Links = Links.ForCategory(response) };
    }

    /// <summary>Adds a category.</summary>
    [HttpPost]
    [Authorize(Policy = Policies.AdminOnly)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<CategoryResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<CategoryResponse>> Create(SaveCategoryRequest request, CancellationToken cancellationToken)
    {
        var category = await categories.AddAsync(new CategoryRequest(request.Name, request.Image, request.ParentId), cancellationToken);
        SetETag(category.Version);
        return CreatedAtAction(nameof(Get), new { id = category.Id }, CategoryResponse.From(category));
    }

    /// <summary>Replaces the data of a category.</summary>
    /// <remarks>
    /// Send the <c>ETag</c> you got when you read the category as <c>If-Match</c> to make sure you do not overwrite a change
    /// someone else made in the meantime (412 if you do). Without the header, whatever is stored is replaced.
    /// The new version is returned in the <c>ETag</c> header.
    /// </remarks>
    [HttpPut("{id:int}")]
    [Authorize(Policy = Policies.AdminOnly)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<CategoryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status412PreconditionFailed)]
    public async Task<ActionResult<CategoryResponse>> Update(int id, SaveCategoryRequest request, CancellationToken cancellationToken)
    {
        var category = await categories.UpdateAsync(id, new CategoryRequest(request.Name, request.Image, request.ParentId), IfMatchVersion(), cancellationToken);
        SetETag(category.Version);
        return Ok(CategoryResponse.From(category));
    }

    /// <summary>Deletes a category together with all its products. A category that has subcategories cannot be deleted.</summary>
    /// <remarks>Send the <c>ETag</c> you read as <c>If-Match</c> to delete the category only if nobody changed it since (412 otherwise).</remarks>
    [HttpDelete("{id:int}")]
    [Authorize(Policy = Policies.AdminOnly)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status412PreconditionFailed)]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        await categories.DeleteAsync(id, IfMatchVersion(), cancellationToken);
        return NoContent();
    }
}
