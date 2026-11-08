using CatalogService.Application.Abstractions;
using CatalogService.Application.Exceptions;
using CatalogService.Application.Services;
using CatalogService.Domain.Entities;
using CatalogService.Domain.Exceptions;
using NSubstitute;

namespace CatalogService.UnitTests.Application;

public class ProductServiceTests
{
    private readonly IProductRepository _products = Substitute.For<IProductRepository>();
    private readonly ICategoryRepository _categories = Substitute.For<ICategoryRepository>();
    private readonly ProductService _service;

    public ProductServiceTests()
    {
        _service = new ProductService(_products, _categories);
        _categories.GetAsync(1, Arg.Any<CancellationToken>()).Returns(new Category("Kitchen", null, null));
    }

    private static ProductRequest Request(int categoryId = 1, string name = "Mug", int amount = 5) =>
        new(name, categoryId, Price: 9.50m, Amount: amount, Description: "<p>Nice</p>");

    [Theory]
    [InlineData(0, 10)]
    [InlineData(1, 0)]
    [InlineData(1, Paging.MaxPageSize + 1)]
    public async Task ListAsync_WithInvalidPaging_FailsValidationBeforeTouchingTheRepository(int page, int pageSize)
    {
        await Assert.ThrowsAsync<ValidationFailedException>(() =>
            _service.ListAsync(null, page, pageSize, CancellationToken.None));

        await _products.DidNotReceiveWithAnyArgs().ListAsync(default, default, default, default);
    }

    [Fact]
    public async Task ListAsync_PassesFilterAndPagingToTheRepository()
    {
        var page = new PagedResult<Product>([], Page: 3, PageSize: 5, TotalCount: 11);
        _products.ListAsync(1, 3, 5, Arg.Any<CancellationToken>()).Returns(page);

        var result = await _service.ListAsync(1, 3, 5, CancellationToken.None);

        Assert.Same(page, result);
        Assert.Equal(3, result.TotalPages);
    }

    [Fact]
    public async Task AddAsync_ValidRequest_PersistsProduct()
    {
        var result = await _service.AddAsync(Request(), CancellationToken.None);

        Assert.Equal("Mug", result.Name);
        Assert.Equal("<p>Nice</p>", result.Description);
        await _products.Received(1).AddAsync(result, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AddAsync_UnknownCategory_FailsValidationAndStoresNothing()
    {
        await Assert.ThrowsAsync<ValidationFailedException>(() =>
            _service.AddAsync(Request(categoryId: 99), CancellationToken.None));

        await _products.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Fact]
    public async Task AddAsync_NonPositiveAmount_FailsValidation() =>
        await Assert.ThrowsAsync<ValidationFailedException>(() =>
            _service.AddAsync(Request(amount: 0), CancellationToken.None));

    [Fact]
    public async Task UpdateAsync_UnknownProduct_ThrowsNotFound()
    {
        _products.GetAsync(5, Arg.Any<CancellationToken>()).Returns((Product?)null);

        await Assert.ThrowsAsync<NotFoundException>(() => _service.UpdateAsync(5, Request(), null, CancellationToken.None));
    }

    [Fact]
    public async Task UpdateAsync_MovingToUnknownCategory_FailsValidationAndKeepsProductUnchanged()
    {
        var product = new Product("Mug", null, null, 1, 9.50m, 5);
        _products.GetAsync(5, Arg.Any<CancellationToken>()).Returns(product);

        await Assert.ThrowsAsync<ValidationFailedException>(() =>
            _service.UpdateAsync(5, Request(categoryId: 99, name: "Changed"), null, CancellationToken.None));

        Assert.Equal("Mug", product.Name);
        await _products.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Fact]
    public async Task UpdateAsync_ValidRequest_AppliesChangesAndPersists()
    {
        var product = new Product("Mug", null, null, 1, 9.50m, 5);
        _products.GetAsync(5, Arg.Any<CancellationToken>()).Returns(product);

        var result = await _service.UpdateAsync(5, Request(name: "Big mug", amount: 8), null, CancellationToken.None);

        Assert.Equal("Big mug", result.Name);
        Assert.Equal(8, result.Amount);
        await _products.Received(1).UpdateAsync(product, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DeleteAsync_UnknownProduct_ThrowsNotFound()
    {
        _products.GetAsync(5, Arg.Any<CancellationToken>()).Returns((Product?)null);

        await Assert.ThrowsAsync<NotFoundException>(() => _service.DeleteAsync(5, null, CancellationToken.None));
    }

    [Fact]
    public async Task DeleteAsync_ExistingProduct_IsDeleted()
    {
        var product = new Product("Mug", null, null, 1, 9.50m, 5);
        _products.GetAsync(5, Arg.Any<CancellationToken>()).Returns(product);

        await _service.DeleteAsync(5, null, CancellationToken.None);

        await _products.Received(1).DeleteAsync(product, Arg.Any<CancellationToken>());
    }
}
