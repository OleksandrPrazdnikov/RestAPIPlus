using CatalogService.Api.Caching;
using CatalogService.Application.Abstractions;
using HotChocolate.Authorization;
using Microsoft.AspNetCore.OutputCaching;

namespace CatalogService.Api.GraphQL;

public sealed record AddCategoryInput(string Name, Uri? Image = null, int? ParentId = null);

/// <param name="Id">Category to change.</param>
/// <param name="Name">The new name.</param>
/// <param name="Image">The new image, or none.</param>
/// <param name="ParentId">The new parent, or none for a top-level category.</param>
/// <param name="ExpectedVersion">The version you read; the change fails with PRECONDITION_FAILED when someone changed it since.</param>
public sealed record UpdateCategoryInput(int Id, string Name, Uri? Image = null, int? ParentId = null, int? ExpectedVersion = null);

public sealed record AddProductInput(string Name, int CategoryId, decimal Price, int Amount, string? Description = null, Uri? Image = null);

/// <param name="Id">Product to change.</param>
/// <param name="Name">The new name.</param>
/// <param name="CategoryId">The category the product belongs to.</param>
/// <param name="Price">The new price.</param>
/// <param name="Amount">How many are in stock.</param>
/// <param name="Description">The new description.</param>
/// <param name="Image">The new image, or none.</param>
/// <param name="ExpectedVersion">The version you read; the change fails with PRECONDITION_FAILED when someone changed it since.</param>
public sealed record UpdateProductInput(
    int Id,
    string Name,
    int CategoryId,
    decimal Price,
    int Amount,
    string? Description = null,
    Uri? Image = null,
    int? ExpectedVersion = null);

/// <summary>
/// Changing the catalog: the admin role only (policy AdminOnly, as POST/PUT/DELETE in the REST API).
/// Every change goes through the same application services as the REST API, so the rules, the version checks
/// and the integration events (outbox) are the same. A change also drops the cached REST lists.
/// </summary>
public sealed class CatalogMutation
{
    [Authorize(Policy = GraphQLPolicies.Change)]
    public async Task<CategoryNode> AddCategoryAsync(
        AddCategoryInput input,
        [Service] ICategoryService categories,
        [Service] IOutputCacheStore cache,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var category = await categories.AddAsync(new CategoryRequest(input.Name, input.Image, input.ParentId), cancellationToken);
        await EvictListsAsync(cache, cancellationToken);
        return CategoryNode.From(category);
    }

    [Authorize(Policy = GraphQLPolicies.Change)]
    public async Task<CategoryNode> UpdateCategoryAsync(
        UpdateCategoryInput input,
        [Service] ICategoryService categories,
        [Service] IOutputCacheStore cache,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var category = await categories.UpdateAsync(
            input.Id, new CategoryRequest(input.Name, input.Image, input.ParentId), input.ExpectedVersion, cancellationToken);
        await EvictListsAsync(cache, cancellationToken);
        return CategoryNode.From(category);
    }

    /// <summary>Deletes a category together with all its products. A category that has subcategories cannot be deleted.</summary>
    /// <returns>The id of the deleted category.</returns>
    [Authorize(Policy = GraphQLPolicies.Change)]
    public async Task<int> DeleteCategoryAsync(
        int id,
        int? expectedVersion,
        [Service] ICategoryService categories,
        [Service] IOutputCacheStore cache,
        CancellationToken cancellationToken)
    {
        await categories.DeleteAsync(id, expectedVersion, cancellationToken);
        await EvictListsAsync(cache, cancellationToken);
        return id;
    }

    [Authorize(Policy = GraphQLPolicies.Change)]
    public async Task<ProductNode> AddProductAsync(
        AddProductInput input,
        [Service] IProductService products,
        [Service] IOutputCacheStore cache,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var product = await products.AddAsync(
            new ProductRequest(input.Name, input.CategoryId, input.Price, input.Amount, input.Description, input.Image), cancellationToken);
        await EvictListsAsync(cache, cancellationToken);
        return ProductNode.From(product);
    }

    [Authorize(Policy = GraphQLPolicies.Change)]
    public async Task<ProductNode> UpdateProductAsync(
        UpdateProductInput input,
        [Service] IProductService products,
        [Service] IOutputCacheStore cache,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var product = await products.UpdateAsync(
            input.Id,
            new ProductRequest(input.Name, input.CategoryId, input.Price, input.Amount, input.Description, input.Image),
            input.ExpectedVersion,
            cancellationToken);
        await EvictListsAsync(cache, cancellationToken);
        return ProductNode.From(product);
    }

    /// <returns>The id of the deleted product.</returns>
    [Authorize(Policy = GraphQLPolicies.Change)]
    public async Task<int> DeleteProductAsync(
        int id,
        int? expectedVersion,
        [Service] IProductService products,
        [Service] IOutputCacheStore cache,
        CancellationToken cancellationToken)
    {
        await products.DeleteAsync(id, expectedVersion, cancellationToken);
        await EvictListsAsync(cache, cancellationToken);
        return id;
    }

    private static ValueTask EvictListsAsync(IOutputCacheStore cache, CancellationToken cancellationToken) =>
        cache.EvictByTagAsync(CatalogListCachePolicy.Tag, cancellationToken);
}
