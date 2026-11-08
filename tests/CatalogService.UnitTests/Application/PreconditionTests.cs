using CatalogService.Application.Abstractions;
using CatalogService.Application.Exceptions;
using CatalogService.Application.Services;
using CatalogService.Domain.Entities;
using NSubstitute;

namespace CatalogService.UnitTests.Application;

/// <summary>If-Match semantics at the service level: a stale version is refused before anything is written.</summary>
public class PreconditionTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private readonly IProductRepository _products = Substitute.For<IProductRepository>();
    private readonly ICategoryRepository _categories = Substitute.For<ICategoryRepository>();

    private static Product ProductAtVersion(int version)
    {
        var product = new Product("Mug", null, null, 1, 1m, 1);
        for (var i = 0; i < version; i++)
        {
            product.Update("Mug", null, null, 1, 1m, 1);
        }

        return product;
    }

    private static Category CategoryAtVersion(int version)
    {
        var category = new Category("Books", null, null);
        for (var i = 0; i < version; i++)
        {
            category.Update("Books", null, null);
        }

        return category;
    }

    private static ProductRequest Request() => new("Mug", 1, 2m, 3);

    [Fact]
    public async Task Product_Update_WithStaleVersion_ThrowsPreconditionFailedAndWritesNothing()
    {
        _products.GetAsync(5, Ct).Returns(ProductAtVersion(2));
        var service = new ProductService(_products, _categories);

        await Assert.ThrowsAsync<PreconditionFailedException>(() => service.UpdateAsync(5, Request(), expectedVersion: 1, Ct));

        await _products.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Fact]
    public async Task Product_Update_WithCurrentVersion_Succeeds()
    {
        _products.GetAsync(5, Ct).Returns(ProductAtVersion(2));
        _categories.GetAsync(1, Ct).Returns(new Category("Kitchen", null, null));
        var service = new ProductService(_products, _categories);

        var result = await service.UpdateAsync(5, Request(), expectedVersion: 2, Ct);

        Assert.Equal(3, result.Version);
        await _products.Received(1).UpdateAsync(result, Ct);
    }

    [Fact]
    public async Task Product_Delete_WithStaleVersion_ThrowsPreconditionFailedAndDeletesNothing()
    {
        _products.GetAsync(5, Ct).Returns(ProductAtVersion(1));
        var service = new ProductService(_products, _categories);

        await Assert.ThrowsAsync<PreconditionFailedException>(() => service.DeleteAsync(5, expectedVersion: 0, Ct));

        await _products.DidNotReceiveWithAnyArgs().DeleteAsync(default!, default);
    }

    [Fact]
    public async Task Product_WithoutExpectedVersion_ChangesWhateverIsStored()
    {
        _products.GetAsync(5, Ct).Returns(ProductAtVersion(7));
        _categories.GetAsync(1, Ct).Returns(new Category("Kitchen", null, null));
        var service = new ProductService(_products, _categories);

        await service.UpdateAsync(5, Request(), expectedVersion: null, Ct);
        await service.DeleteAsync(5, expectedVersion: null, Ct);

        await _products.ReceivedWithAnyArgs(1).UpdateAsync(default!, default);
        await _products.ReceivedWithAnyArgs(1).DeleteAsync(default!, default);
    }

    [Fact]
    public async Task Category_Update_WithStaleVersion_ThrowsPreconditionFailedAndWritesNothing()
    {
        _categories.GetAsync(1, Ct).Returns(CategoryAtVersion(3));
        var service = new CategoryService(_categories);

        await Assert.ThrowsAsync<PreconditionFailedException>(() => service.UpdateAsync(1, new CategoryRequest("Books"), expectedVersion: 2, Ct));

        await _categories.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Fact]
    public async Task Category_Delete_WithStaleVersion_ThrowsPreconditionFailedAndDeletesNothing()
    {
        _categories.GetAsync(1, Ct).Returns(CategoryAtVersion(1));
        var service = new CategoryService(_categories);

        await Assert.ThrowsAsync<PreconditionFailedException>(() => service.DeleteAsync(1, expectedVersion: 0, Ct));

        await _categories.DidNotReceiveWithAnyArgs().DeleteWithProductsAsync(default!, default);
    }

    [Fact]
    public async Task Category_Delete_WithCurrentVersion_Succeeds()
    {
        var category = CategoryAtVersion(1);
        _categories.GetAsync(1, Ct).Returns(category);
        var service = new CategoryService(_categories);

        await service.DeleteAsync(1, expectedVersion: 1, Ct);

        await _categories.Received(1).DeleteWithProductsAsync(category, Ct);
    }
}
