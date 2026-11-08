using CatalogService.Application.Exceptions;
using CatalogService.Domain.Entities;
using CatalogService.Infrastructure.Persistence.Repositories;

namespace CatalogService.IntegrationTests;

/// <summary>Two requests read the same row; the second write must lose instead of silently overwriting the first.</summary>
public class ConcurrencyTests(CatalogDatabaseFixture database) : IClassFixture<CatalogDatabaseFixture>
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private async Task<(Category Category, Product Product)> SeedAsync()
    {
        await using var context = database.CreateContext();
        var category = new Category($"Cat-{Guid.NewGuid():N}"[..20], null, null);
        await new CategoryRepository(context).AddAsync(category, Ct);
        var product = new Product("Mug", null, null, category.Id, 1m, 1);
        await new ProductRepository(context).AddAsync(product, Ct);
        return (category, product);
    }

    [Fact]
    public async Task Product_SecondConcurrentUpdate_ThrowsConflict()
    {
        var (_, seeded) = await SeedAsync();
        await using var first = database.CreateContext();
        await using var second = database.CreateContext();
        var firstRepository = new ProductRepository(first);
        var secondRepository = new ProductRepository(second);
        var a = (await firstRepository.GetAsync(seeded.Id, Ct))!;
        var b = (await secondRepository.GetAsync(seeded.Id, Ct))!;

        a.Update("From A", null, null, a.CategoryId, 1m, 1);
        await firstRepository.UpdateAsync(a, Ct);
        b.Update("From B", null, null, b.CategoryId, 1m, 1);

        await Assert.ThrowsAsync<ConflictException>(() => secondRepository.UpdateAsync(b, Ct));
        await using var verify = database.CreateContext();
        var stored = (await new ProductRepository(verify).GetAsync(seeded.Id, Ct))!;
        Assert.Equal("From A", stored.Name);
        Assert.Equal(1, stored.Version);
    }

    [Fact]
    public async Task Product_DeleteAfterAnotherUpdate_ThrowsConflict()
    {
        var (_, seeded) = await SeedAsync();
        await using var first = database.CreateContext();
        await using var second = database.CreateContext();
        var firstRepository = new ProductRepository(first);
        var secondRepository = new ProductRepository(second);
        var a = (await firstRepository.GetAsync(seeded.Id, Ct))!;
        var b = (await secondRepository.GetAsync(seeded.Id, Ct))!;

        a.Update("Changed", null, null, a.CategoryId, 1m, 1);
        await firstRepository.UpdateAsync(a, Ct);

        await Assert.ThrowsAsync<ConflictException>(() => secondRepository.DeleteAsync(b, Ct));
        await using var verify = database.CreateContext();
        Assert.NotNull(await new ProductRepository(verify).GetAsync(seeded.Id, Ct));
    }

    [Fact]
    public async Task Product_DeleteAfterAnotherDelete_ThrowsConflict()
    {
        var (_, seeded) = await SeedAsync();
        await using var first = database.CreateContext();
        await using var second = database.CreateContext();
        var firstRepository = new ProductRepository(first);
        var secondRepository = new ProductRepository(second);
        var a = (await firstRepository.GetAsync(seeded.Id, Ct))!;
        var b = (await secondRepository.GetAsync(seeded.Id, Ct))!;

        await firstRepository.DeleteAsync(a, Ct);

        await Assert.ThrowsAsync<ConflictException>(() => secondRepository.DeleteAsync(b, Ct));
    }

    [Fact]
    public async Task Category_SecondConcurrentUpdate_ThrowsConflict()
    {
        var (seeded, _) = await SeedAsync();
        await using var first = database.CreateContext();
        await using var second = database.CreateContext();
        var firstRepository = new CategoryRepository(first);
        var secondRepository = new CategoryRepository(second);
        var a = (await firstRepository.GetAsync(seeded.Id, Ct))!;
        var b = (await secondRepository.GetAsync(seeded.Id, Ct))!;

        a.Update("From A", null, null);
        await firstRepository.UpdateAsync(a, Ct);
        b.Update("From B", null, null);

        await Assert.ThrowsAsync<ConflictException>(() => secondRepository.UpdateAsync(b, Ct));
    }

    [Fact]
    public async Task Category_DeleteWithProductsAfterAnotherUpdate_ThrowsConflictAndKeepsTheProducts()
    {
        var (seededCategory, seededProduct) = await SeedAsync();
        await using var first = database.CreateContext();
        await using var second = database.CreateContext();
        var firstRepository = new CategoryRepository(first);
        var secondRepository = new CategoryRepository(second);
        var a = (await firstRepository.GetAsync(seededCategory.Id, Ct))!;
        var b = (await secondRepository.GetAsync(seededCategory.Id, Ct))!;

        a.Update("Renamed", null, null);
        await firstRepository.UpdateAsync(a, Ct);

        await Assert.ThrowsAsync<ConflictException>(() => secondRepository.DeleteWithProductsAsync(b, Ct));
        await using var verify = database.CreateContext();
        Assert.NotNull(await new ProductRepository(verify).GetAsync(seededProduct.Id, Ct));
    }
}
