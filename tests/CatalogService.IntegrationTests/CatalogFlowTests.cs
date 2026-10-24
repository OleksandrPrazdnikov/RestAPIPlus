using CatalogService.Application;
using CatalogService.Application.Abstractions;
using CatalogService.Application.Exceptions;
using CatalogService.Domain.Exceptions;
using CatalogService.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace CatalogService.IntegrationTests;

/// <summary>Business logic and data access wired together through DI, the way a host would compose them.</summary>
public sealed class CatalogFlowTests : IClassFixture<CatalogDatabaseFixture>, IDisposable
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private readonly ServiceProvider _provider;

    public CatalogFlowTests(CatalogDatabaseFixture database) =>
        _provider = new ServiceCollection()
            .AddCatalogApplication()
            .AddCatalogInfrastructure(database.ConnectionString)
            .BuildServiceProvider(validateScopes: true);

    public void Dispose() => _provider.Dispose();

    // One scope per call mimics one request per operation.
    private async Task<T> InScopeAsync<T>(Func<ICategoryService, IProductService, Task<T>> action)
    {
        using var scope = _provider.CreateScope();
        return await action(
            scope.ServiceProvider.GetRequiredService<ICategoryService>(),
            scope.ServiceProvider.GetRequiredService<IProductService>());
    }

    [Fact]
    public async Task CatalogLifecycle_EnforcesBusinessRulesAgainstTheRealDatabase()
    {
        var root = await InScopeAsync((c, _) => c.AddAsync(new CategoryRequest("Electronics"), Ct));
        var child = await InScopeAsync((c, _) => c.AddAsync(new CategoryRequest("Phones", ParentId: root.Id), Ct));
        var product = await InScopeAsync((_, p) => p.AddAsync(
            new ProductRequest("Phone", child.Id, Price: 499.99m, Amount: 10, Description: "<p>Smart</p>"), Ct));

        // A category with a subcategory or with products cannot be removed.
        await Assert.ThrowsAsync<ConflictException>(() => InScopeAsync(async (c, _) => { await c.DeleteAsync(root.Id, Ct); return 0; }));
        await Assert.ThrowsAsync<ConflictException>(() => InScopeAsync(async (c, _) => { await c.DeleteAsync(child.Id, Ct); return 0; }));

        // The tree cannot be turned into a loop.
        await Assert.ThrowsAsync<ConflictException>(() =>
            InScopeAsync((c, _) => c.UpdateAsync(root.Id, new CategoryRequest("Electronics", ParentId: child.Id), Ct)));

        // A product needs an existing category.
        await Assert.ThrowsAsync<ValidationFailedException>(() =>
            InScopeAsync((_, p) => p.AddAsync(new ProductRequest("Ghost", CategoryId: int.MaxValue, Price: 1m, Amount: 1), Ct)));

        var updated = await InScopeAsync((_, p) => p.UpdateAsync(
            product.Id, new ProductRequest("Phone X", child.Id, Price: 599.00m, Amount: 4), Ct));
        Assert.Equal("Phone X", updated.Name);
        Assert.Null(updated.Description);

        // Everything can be removed bottom-up.
        await InScopeAsync(async (_, p) => { await p.DeleteAsync(product.Id, Ct); return 0; });
        await InScopeAsync(async (c, _) => { await c.DeleteAsync(child.Id, Ct); return 0; });
        await InScopeAsync(async (c, _) => { await c.DeleteAsync(root.Id, Ct); return 0; });

        Assert.Null(await InScopeAsync((c, _) => c.GetAsync(root.Id, Ct)));
        Assert.Null(await InScopeAsync((_, p) => p.GetAsync(product.Id, Ct)));
    }
}
