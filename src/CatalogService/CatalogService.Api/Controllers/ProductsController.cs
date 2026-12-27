using System.ComponentModel.DataAnnotations;
using ApiCommon;
using Asp.Versioning;
using CatalogService.Api.Caching;
using CatalogService.Api.Contracts;
using CatalogService.Api.Hypermedia;
using CatalogService.Application.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;

namespace CatalogService.Api.Controllers;

[ApiVersion("1.0")]
[ApiVersion("2.0")]
[Route("api/v{version:apiVersion}/products")]
public sealed class ProductsController(IProductService products) : CatalogControllerBase
{
    /// <summary>
    /// Lists products ordered by name, one page at a time, optionally only those of one category.
    /// The response carries links to the neighbouring pages (Richardson level 3).
    /// </summary>
    /// <param name="categoryId">Return only the products of this category.</param>
    /// <param name="page">Page number, starting at 1.</param>
    /// <param name="pageSize">Products per page.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <remarks>Cached for one minute per page and category; a change of the catalog shows up at once.</remarks>
    [HttpGet]
    [OutputCache(PolicyName = CatalogListCachePolicy.Name)]
    [ResponseCache(Duration = 60, Location = ResponseCacheLocation.Client)]
    [ProducesResponseType<PagedResponse<ProductResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResponse<ProductResponse>>> List(
        [FromQuery] int? categoryId,
        [FromQuery, Range(1, int.MaxValue)] int page = 1,
        [FromQuery, Range(1, Paging.MaxPageSize)] int pageSize = Paging.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var result = await products.ListAsync(categoryId, page, pageSize, cancellationToken);
        var links = Links;
        return Ok(result.ToResponse(
            product =>
            {
                var response = ProductResponse.From(product);
                return response with { Links = [new Link("self", links.Product(response.Id))] };
            },
            links.ForProductPage(categoryId, result.Page, result.PageSize, result.TotalPages)));
    }

    /// <summary>Gets a product together with the links to what can be done with it (Richardson level 3).</summary>
    /// <remarks>The <c>ETag</c> response header is the version of the product; send it back as <c>If-Match</c> when changing or deleting it.</remarks>
    [HttpGet("{id:int}")]
    [ProducesResponseType<ProductResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductResponse>> Get(int id, CancellationToken cancellationToken)
    {
        var product = await products.GetAsync(id, cancellationToken);
        if (product is null)
        {
            return Problem(statusCode: StatusCodes.Status404NotFound, title: "Resource not found", detail: $"Product {id} was not found.");
        }

        var response = ProductResponse.From(product);
        SetETag(product.Version);
        return response with { Links = Links.ForProduct(response) };
    }

    /// <summary>Gets the properties of a product as key/value pairs, for example <c>{"brand": "Samsung", "model": "S10"}</c>.</summary>
    /// <remarks>The properties are sample data for now: the catalog does not store them.</remarks>
    /// <param name="id">Id of the product.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpGet("{id:int}/properties")]
    [ProducesResponseType<IReadOnlyDictionary<string, string>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyDictionary<string, string>>> GetProperties(int id, CancellationToken cancellationToken)
    {
        var properties = await products.GetPropertiesAsync(id, cancellationToken);
        return properties is null
            ? Problem(statusCode: StatusCodes.Status404NotFound, title: "Resource not found", detail: $"Product {id} was not found.")
            : Ok(properties);
    }

    /// <summary>Adds a product to an existing category.</summary>
    [HttpPost]
    [Authorize(Policy = Policies.AdminOnly)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProductResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ProductResponse>> Create(SaveProductRequest request, CancellationToken cancellationToken)
    {
        var product = await products.AddAsync(ToServiceRequest(request), cancellationToken);
        SetETag(product.Version);
        return CreatedAtAction(nameof(Get), new { id = product.Id }, ProductResponse.From(product));
    }

    /// <summary>Replaces the data of a product.</summary>
    /// <remarks>
    /// Send the <c>ETag</c> you got when you read the product as <c>If-Match</c> to make sure you do not overwrite a change
    /// someone else made in the meantime (412 if you do). Without the header, whatever is stored is replaced.
    /// The new version is returned in the <c>ETag</c> header.
    /// </remarks>
    [HttpPut("{id:int}")]
    [Authorize(Policy = Policies.AdminOnly)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProductResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status412PreconditionFailed)]
    public async Task<ActionResult<ProductResponse>> Update(int id, SaveProductRequest request, CancellationToken cancellationToken)
    {
        var product = await products.UpdateAsync(id, ToServiceRequest(request), IfMatchVersion(), cancellationToken);
        SetETag(product.Version);
        return Ok(ProductResponse.From(product));
    }

    /// <summary>Deletes a product.</summary>
    /// <remarks>Send the <c>ETag</c> you read as <c>If-Match</c> to delete the product only if nobody changed it since (412 otherwise).</remarks>
    [HttpDelete("{id:int}")]
    [Authorize(Policy = Policies.AdminOnly)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status412PreconditionFailed)]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        await products.DeleteAsync(id, IfMatchVersion(), cancellationToken);
        return NoContent();
    }

    private static ProductRequest ToServiceRequest(SaveProductRequest request) =>
        new(request.Name, request.CategoryId, request.Price, request.Amount, request.Description, request.Image);
}
