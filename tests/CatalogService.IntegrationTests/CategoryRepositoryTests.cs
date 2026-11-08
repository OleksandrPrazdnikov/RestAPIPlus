using CatalogService.Domain.Entities;
using CatalogService.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;

namespace CatalogService.IntegrationTests;

public class CategoryRepositoryTests(CatalogDatabaseFixture database) : IClassFixture<CatalogDatabaseFixture>
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private async Task<Category> AddAsync(string name, int? parentId = null, Uri? image = null)
    {
        await using var context = database.CreateContext();
        var category = new Category(name, image, parentId);
        await new CategoryRepository(context).AddAsync(category, Ct);
        return category;
    }

    [Fact]
    public async Task AddAsync_AssignsIdAndPersistsAllFields()
    {
        var parent = await AddAsync("Parent");
        var image = new Uri("https://cdn.example.com/child.png");

        var added = await AddAsync("Child", parent.Id, image);

        await using var context = database.CreateContext();
        var loaded = await new CategoryRepository(context).GetAsync(added.Id, Ct);
        Assert.NotNull(loaded);
        Assert.True(added.Id > 0);
        Assert.Equal("Child", loaded.Name);
        Assert.Equal(image, loaded.Image);
        Assert.Equal(parent.Id, loaded.ParentId);
    }

    [Fact]
    public async Task GetAsync_UnknownId_ReturnsNull()
    {
        await using var context = database.CreateContext();

        Assert.Null(await new CategoryRepository(context).GetAsync(int.MaxValue, Ct));
    }

    [Fact]
    public async Task ListAsync_ReturnsCategoriesOrderedByName()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var second = await AddAsync($"{suffix}-b");
        var first = await AddAsync($"{suffix}-a");

        await using var context = database.CreateContext();
        var listed = (await new CategoryRepository(context).ListAsync(Ct)).Where(c => c.Name.StartsWith(suffix, StringComparison.Ordinal));

        Assert.Equal([first.Id, second.Id], listed.Select(c => c.Id));
    }

    [Fact]
    public async Task ListAsync_Paged_ReturnsTheRequestedPageWithTheTotalCount()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        await AddAsync($"{suffix}-b");
        await AddAsync($"{suffix}-a");

        await using var context = database.CreateContext();
        var page = await new CategoryRepository(context).ListAsync(page: 1, pageSize: 1, Ct);

        Assert.Single(page.Items);
        Assert.True(page.TotalCount >= 2);
    }

    [Fact]
    public async Task DeleteWithProductsAsync_RemovesTheCategoryAndItsProductsOnly()
    {
        var doomed = await AddAsync("Doomed");
        var survivor = await AddAsync("Survivor");
        int doomedProductId;
        int survivorProductId;
        await using (var context = database.CreateContext())
        {
            var products = new ProductRepository(context);
            var inDoomed = new Product("Gone", null, null, doomed.Id, 1m, 1);
            var inSurvivor = new Product("Kept", null, null, survivor.Id, 1m, 1);
            await products.AddAsync(inDoomed, Ct);
            await products.AddAsync(inSurvivor, Ct);
            doomedProductId = inDoomed.Id;
            survivorProductId = inSurvivor.Id;
        }

        await using (var context = database.CreateContext())
        {
            var repository = new CategoryRepository(context);
            await repository.DeleteWithProductsAsync((await repository.GetAsync(doomed.Id, Ct))!, Ct);
        }

        await using var verify = database.CreateContext();
        Assert.Null(await new CategoryRepository(verify).GetAsync(doomed.Id, Ct));
        Assert.Null(await new ProductRepository(verify).GetAsync(doomedProductId, Ct));
        Assert.NotNull(await new ProductRepository(verify).GetAsync(survivorProductId, Ct));
    }

    [Fact]
    public async Task DeleteWithProductsAsync_WhenTheCategoryHasChildren_RollsBackTheProductDeletion()
    {
        var parent = await AddAsync("Parent");
        await AddAsync("Child", parent.Id);
        int productId;
        await using (var context = database.CreateContext())
        {
            var product = new Product("Stays", null, null, parent.Id, 1m, 1);
            await new ProductRepository(context).AddAsync(product, Ct);
            productId = product.Id;
        }

        await using (var context = database.CreateContext())
        {
            var repository = new CategoryRepository(context);
            var tracked = (await repository.GetAsync(parent.Id, Ct))!;
            await Assert.ThrowsAsync<DbUpdateException>(() => repository.DeleteWithProductsAsync(tracked, Ct));
        }

        await using var verify = database.CreateContext();
        Assert.NotNull(await new ProductRepository(verify).GetAsync(productId, Ct));
    }

    [Fact]
    public async Task UpdateAsync_PersistsChangesAndCanClearOptionalValues()
    {
        var parent = await AddAsync("Parent");
        var added = await AddAsync("Child", parent.Id, new Uri("https://cdn.example.com/a.png"));

        await using (var context = database.CreateContext())
        {
            var repository = new CategoryRepository(context);
            var tracked = (await repository.GetAsync(added.Id, Ct))!;
            tracked.Update("Renamed", image: null, parentId: null);
            await repository.UpdateAsync(tracked, Ct);
        }

        await using var verify = database.CreateContext();
        var loaded = (await new CategoryRepository(verify).GetAsync(added.Id, Ct))!;
        Assert.Equal("Renamed", loaded.Name);
        Assert.Null(loaded.Image);
        Assert.Null(loaded.ParentId);
    }

    [Fact]
    public async Task DeleteAsync_RemovesTheRow()
    {
        var added = await AddAsync("Temporary");

        await using (var context = database.CreateContext())
        {
            var repository = new CategoryRepository(context);
            await repository.DeleteAsync((await repository.GetAsync(added.Id, Ct))!, Ct);
        }

        await using var verify = database.CreateContext();
        Assert.Null(await new CategoryRepository(verify).GetAsync(added.Id, Ct));
    }

    [Fact]
    public async Task HasChildrenAsync_ReflectsSubcategories()
    {
        var parent = await AddAsync("Parent");
        var leaf = await AddAsync("Leaf", parent.Id);

        await using var context = database.CreateContext();
        var repository = new CategoryRepository(context);
        Assert.True(await repository.HasChildrenAsync(parent.Id, Ct));
        Assert.False(await repository.HasChildrenAsync(leaf.Id, Ct));
    }

    [Fact]
    public async Task DeleteAsync_ParentWithChildren_IsRejectedByTheDatabase()
    {
        var parent = await AddAsync("Parent");
        await AddAsync("Child", parent.Id);

        await using var context = database.CreateContext();
        var repository = new CategoryRepository(context);
        var tracked = (await repository.GetAsync(parent.Id, Ct))!;

        await Assert.ThrowsAsync<DbUpdateException>(() => repository.DeleteAsync(tracked, Ct));
    }

    [Fact]
    public async Task AddAsync_WithUnknownParent_IsRejectedByTheDatabase()
    {
        await using var context = database.CreateContext();

        await Assert.ThrowsAsync<DbUpdateException>(() =>
            new CategoryRepository(context).AddAsync(new Category("Orphan", null, int.MaxValue), Ct));
    }
}
