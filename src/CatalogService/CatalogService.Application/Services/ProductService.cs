using CatalogService.Application.Abstractions;
using CatalogService.Application.Exceptions;
using CatalogService.Domain.Entities;
using CatalogService.Domain.Exceptions;

namespace CatalogService.Application.Services;

public sealed class ProductService(IProductRepository products, ICategoryRepository categories) : IProductService
{
    public Task<Product?> GetAsync(int id, CancellationToken cancellationToken) =>
        products.GetAsync(id, cancellationToken);

    public Task<PagedResult<Product>> ListAsync(int? categoryId, int page, int pageSize, CancellationToken cancellationToken)
    {
        Paging.Validate(page, pageSize);
        return products.ListAsync(categoryId, page, pageSize, cancellationToken);
    }

    public async Task<IReadOnlyDictionary<string, string>?> GetPropertiesAsync(int id, CancellationToken cancellationToken)
    {
        var product = await products.GetAsync(id, cancellationToken).ConfigureAwait(false);
        return product is null ? null : ProductProperties.For(product);
    }

    public async Task<Product> AddAsync(ProductRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var product = new Product(request.Name, request.Description, request.Image, request.CategoryId, request.Price, request.Amount);
        await EnsureCategoryExistsAsync(request.CategoryId, cancellationToken).ConfigureAwait(false);

        await products.AddAsync(product, cancellationToken).ConfigureAwait(false);
        return product;
    }

    public async Task<Product> UpdateAsync(int id, ProductRequest request, int? expectedVersion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var product = await products.GetAsync(id, cancellationToken).ConfigureAwait(false)
            ?? throw NotFoundException.For(nameof(Product), id);
        EnsureVersion(product, expectedVersion);

        await EnsureCategoryExistsAsync(request.CategoryId, cancellationToken).ConfigureAwait(false);

        product.Update(request.Name, request.Description, request.Image, request.CategoryId, request.Price, request.Amount);
        await products.UpdateAsync(product, cancellationToken).ConfigureAwait(false);
        return product;
    }

    public async Task DeleteAsync(int id, int? expectedVersion, CancellationToken cancellationToken)
    {
        var product = await products.GetAsync(id, cancellationToken).ConfigureAwait(false)
            ?? throw NotFoundException.For(nameof(Product), id);
        EnsureVersion(product, expectedVersion);

        await products.DeleteAsync(product, cancellationToken).ConfigureAwait(false);
    }

    private static void EnsureVersion(Product product, int? expectedVersion)
    {
        if (expectedVersion is { } expected && expected != product.Version)
        {
            throw PreconditionFailedException.For(nameof(Product), product.Id);
        }
    }

    private async Task EnsureCategoryExistsAsync(int categoryId, CancellationToken cancellationToken)
    {
        if (await categories.GetAsync(categoryId, cancellationToken).ConfigureAwait(false) is null)
        {
            throw new ValidationFailedException($"Category {categoryId} does not exist.");
        }
    }
}
