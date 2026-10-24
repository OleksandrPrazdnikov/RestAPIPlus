using System.Data.Common;
using CatalogService.Domain.Entities;
using CatalogService.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;

namespace CatalogService.IntegrationTests;

public class ProductRepositoryTests(CatalogDatabaseFixture database) : IClassFixture<CatalogDatabaseFixture>
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private async Task<Category> AddCategoryAsync(string name = "Kitchen")
    {
        await using var context = database.CreateContext();
        var category = new Category(name, null, null);
        await new CategoryRepository(context).AddAsync(category, Ct);
        return category;
    }

    private async Task<Product> AddProductAsync(int categoryId, string name = "Mug", decimal price = 9.50m, string? description = null)
    {
        await using var context = database.CreateContext();
        var product = new Product(name, description, null, categoryId, price, amount: 5);
        await new ProductRepository(context).AddAsync(product, Ct);
        return product;
    }

    [Fact]
    public async Task AddAsync_PersistsAllFieldsIncludingHtmlAndMoney()
    {
        var category = await AddCategoryAsync();
        var image = new Uri("https://cdn.example.com/mug.png");
        const string html = "<div class=\"d\"><p>Ceramic &amp; <b>glazed</b></p></div>";

        Product added;
        await using (var context = database.CreateContext())
        {
            added = new Product("Mug", html, image, category.Id, 1234567.89m, 7);
            await new ProductRepository(context).AddAsync(added, Ct);
        }

        await using var verify = database.CreateContext();
        var loaded = (await new ProductRepository(verify).GetAsync(added.Id, Ct))!;
        Assert.Equal("Mug", loaded.Name);
        Assert.Equal(html, loaded.Description);
        Assert.Equal(image, loaded.Image);
        Assert.Equal(category.Id, loaded.CategoryId);
        Assert.Equal(1234567.89m, loaded.Price);
        Assert.Equal(7, loaded.Amount);
    }

    [Fact]
    public async Task ListAsync_ReturnsProductsOrderedByName()
    {
        var category = await AddCategoryAsync();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var second = await AddProductAsync(category.Id, $"{suffix}-b");
        var first = await AddProductAsync(category.Id, $"{suffix}-a");

        await using var context = database.CreateContext();
        var listed = (await new ProductRepository(context).ListAsync(Ct)).Where(p => p.Name.StartsWith(suffix, StringComparison.Ordinal));

        Assert.Equal([first.Id, second.Id], listed.Select(p => p.Id));
    }

    [Fact]
    public async Task UpdateAsync_PersistsChanges()
    {
        var oldCategory = await AddCategoryAsync("Old");
        var newCategory = await AddCategoryAsync("New");
        var added = await AddProductAsync(oldCategory.Id);

        await using (var context = database.CreateContext())
        {
            var repository = new ProductRepository(context);
            var tracked = (await repository.GetAsync(added.Id, Ct))!;
            tracked.Update("Big mug", "<i>new</i>", null, newCategory.Id, 12.00m, 3);
            await repository.UpdateAsync(tracked, Ct);
        }

        await using var verify = database.CreateContext();
        var loaded = (await new ProductRepository(verify).GetAsync(added.Id, Ct))!;
        Assert.Equal("Big mug", loaded.Name);
        Assert.Equal("<i>new</i>", loaded.Description);
        Assert.Equal(newCategory.Id, loaded.CategoryId);
        Assert.Equal(12.00m, loaded.Price);
        Assert.Equal(3, loaded.Amount);
    }

    [Fact]
    public async Task DeleteAsync_RemovesTheRow()
    {
        var category = await AddCategoryAsync();
        var added = await AddProductAsync(category.Id);

        await using (var context = database.CreateContext())
        {
            var repository = new ProductRepository(context);
            await repository.DeleteAsync((await repository.GetAsync(added.Id, Ct))!, Ct);
        }

        await using var verify = database.CreateContext();
        Assert.Null(await new ProductRepository(verify).GetAsync(added.Id, Ct));
    }

    [Fact]
    public async Task AnyInCategoryAsync_ReflectsProducts()
    {
        var withProduct = await AddCategoryAsync();
        var empty = await AddCategoryAsync();
        await AddProductAsync(withProduct.Id);

        await using var context = database.CreateContext();
        var repository = new ProductRepository(context);
        Assert.True(await repository.AnyInCategoryAsync(withProduct.Id, Ct));
        Assert.False(await repository.AnyInCategoryAsync(empty.Id, Ct));
    }

    [Fact]
    public async Task AddAsync_WithUnknownCategory_IsRejectedByTheDatabase()
    {
        await using var context = database.CreateContext();

        await Assert.ThrowsAsync<DbUpdateException>(() =>
            new ProductRepository(context).AddAsync(new Product("Mug", null, null, int.MaxValue, 1m, 1), Ct));
    }

    [Fact]
    public async Task Schema_RejectsNonPositiveAmountEvenWhenTheDomainIsBypassed()
    {
        var category = await AddCategoryAsync();
        await using var context = database.CreateContext();

        await Assert.ThrowsAnyAsync<DbException>(() => context.Database.ExecuteSqlAsync(
            $"INSERT INTO Products (Name, CategoryId, Price, Amount) VALUES ('Raw', {category.Id}, 1, 0)", Ct));
    }
}
