using CatalogService.Application.Abstractions;
using CatalogService.Application.Exceptions;
using CatalogService.Application.Services;
using CatalogService.Domain.Entities;
using CatalogService.Domain.Exceptions;
using NSubstitute;

namespace CatalogService.UnitTests.Application;

public class CategoryServiceTests
{
    private readonly ICategoryRepository _categories = Substitute.For<ICategoryRepository>();
    private readonly CategoryService _service;

    public CategoryServiceTests() => _service = new CategoryService(_categories);

    private static Category WithId(int id, string name = "Category", int? parentId = null)
    {
        var category = new Category(name, null, parentId);
        typeof(Category).GetProperty(nameof(Category.Id))!.SetValue(category, id);
        return category;
    }

    [Fact]
    public async Task AddAsync_RootCategory_IsPersisted()
    {
        var result = await _service.AddAsync(new CategoryRequest("Books"), CancellationToken.None);

        Assert.Equal("Books", result.Name);
        await _categories.Received(1).AddAsync(result, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AddAsync_WithUnknownParent_FailsValidationAndStoresNothing()
    {
        _categories.GetAsync(42, Arg.Any<CancellationToken>()).Returns((Category?)null);

        await Assert.ThrowsAsync<ValidationFailedException>(() =>
            _service.AddAsync(new CategoryRequest("Books", ParentId: 42), CancellationToken.None));

        await _categories.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Fact]
    public async Task AddAsync_WithInvalidName_FailsBeforeTouchingTheRepository()
    {
        await Assert.ThrowsAsync<ValidationFailedException>(() =>
            _service.AddAsync(new CategoryRequest(""), CancellationToken.None));

        await _categories.DidNotReceiveWithAnyArgs().GetAsync(default, default);
        await _categories.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Fact]
    public async Task UpdateAsync_UnknownCategory_ThrowsNotFound()
    {
        _categories.GetAsync(7, Arg.Any<CancellationToken>()).Returns((Category?)null);

        await Assert.ThrowsAsync<NotFoundException>(() =>
            _service.UpdateAsync(7, new CategoryRequest("Books"), null, CancellationToken.None));
    }

    [Fact]
    public async Task UpdateAsync_MovingUnderOwnDescendant_ThrowsConflictAndKeepsEntityUnchanged()
    {
        // 1 (Root) <- 2 (Child) <- 3 (Grandchild); moving 1 under 3 would close a loop.
        var root = WithId(1, "Root");
        var child = WithId(2, "Child", parentId: 1);
        var grandchild = WithId(3, "Grandchild", parentId: 2);
        _categories.GetAsync(1, Arg.Any<CancellationToken>()).Returns(root);
        _categories.GetAsync(2, Arg.Any<CancellationToken>()).Returns(child);
        _categories.GetAsync(3, Arg.Any<CancellationToken>()).Returns(grandchild);

        await Assert.ThrowsAsync<ConflictException>(() =>
            _service.UpdateAsync(1, new CategoryRequest("Renamed", ParentId: 3), null, CancellationToken.None));

        Assert.Equal("Root", root.Name);
        Assert.Null(root.ParentId);
        await _categories.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Fact]
    public async Task UpdateAsync_UnderOwnId_ThrowsConflict()
    {
        _categories.GetAsync(1, Arg.Any<CancellationToken>()).Returns(WithId(1));

        await Assert.ThrowsAsync<ConflictException>(() =>
            _service.UpdateAsync(1, new CategoryRequest("Category", ParentId: 1), null, CancellationToken.None));
    }

    [Fact]
    public async Task UpdateAsync_ToUnrelatedParent_AppliesChangesAndPersists()
    {
        var category = WithId(1, "Old");
        var newParent = WithId(2, "Parent");
        _categories.GetAsync(1, Arg.Any<CancellationToken>()).Returns(category);
        _categories.GetAsync(2, Arg.Any<CancellationToken>()).Returns(newParent);

        var result = await _service.UpdateAsync(1, new CategoryRequest("New", ParentId: 2), null, CancellationToken.None);

        Assert.Equal("New", result.Name);
        Assert.Equal(2, result.ParentId);
        await _categories.Received(1).UpdateAsync(category, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DeleteAsync_UnknownCategory_ThrowsNotFound()
    {
        _categories.GetAsync(9, Arg.Any<CancellationToken>()).Returns((Category?)null);

        await Assert.ThrowsAsync<NotFoundException>(() => _service.DeleteAsync(9, null, CancellationToken.None));
    }

    [Fact]
    public async Task DeleteAsync_CategoryWithSubcategories_ThrowsConflict()
    {
        _categories.GetAsync(1, Arg.Any<CancellationToken>()).Returns(WithId(1));
        _categories.HasChildrenAsync(1, Arg.Any<CancellationToken>()).Returns(true);

        await Assert.ThrowsAsync<ConflictException>(() => _service.DeleteAsync(1, null, CancellationToken.None));

        await _categories.DidNotReceiveWithAnyArgs().DeleteWithProductsAsync(default!, default);
    }

    [Fact]
    public async Task DeleteAsync_CategoryWithoutSubcategories_IsDeletedTogetherWithItsProducts()
    {
        var category = WithId(1);
        _categories.GetAsync(1, Arg.Any<CancellationToken>()).Returns(category);

        await _service.DeleteAsync(1, null, CancellationToken.None);

        await _categories.Received(1).DeleteWithProductsAsync(category, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(-1, 10)]
    [InlineData(1, 0)]
    [InlineData(1, Paging.MaxPageSize + 1)]
    public async Task ListAsync_WithInvalidPaging_FailsValidationBeforeTouchingTheRepository(int page, int pageSize)
    {
        await Assert.ThrowsAsync<ValidationFailedException>(() =>
            _service.ListAsync(page, pageSize, CancellationToken.None));

        await _categories.DidNotReceiveWithAnyArgs().ListAsync(default, default, default);
    }

    [Fact]
    public async Task ListAsync_WithValidPaging_ReturnsTheRepositoryPage()
    {
        var page = new PagedResult<Category>([WithId(1)], Page: 2, PageSize: 1, TotalCount: 3);
        _categories.ListAsync(2, 1, Arg.Any<CancellationToken>()).Returns(page);

        var result = await _service.ListAsync(2, 1, CancellationToken.None);

        Assert.Same(page, result);
        Assert.Equal(3, result.TotalPages);
    }
}
