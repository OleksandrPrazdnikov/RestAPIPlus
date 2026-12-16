using CartService.Application.Abstractions;
using CartService.Domain.Entities;
using CartService.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using RestAPIPlus.Tests;

namespace CartService.IntegrationTests.Messaging;

/// <summary>The atomic, idempotent "update every cart that holds a product" step against a real MongoDB.</summary>
public sealed class ProductChangeRepositoryTests : IDisposable
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private readonly TempDatabase _database = new();
    private readonly ServiceProvider _provider;
    private readonly ICartRepository _repository;

    public ProductChangeRepositoryTests()
    {
        _provider = new ServiceCollection().AddCartInfrastructure(_database.ConnectionString).BuildServiceProvider();
        _repository = _provider.GetRequiredService<ICartRepository>();
    }

    public void Dispose()
    {
        _provider.Dispose();
        _database.Dispose();
    }

    private async Task GivenCartsAsync()
    {
        foreach (var cart in new[]
        {
            new Cart("alice", [new CartItem(1, "Mug", null, 9.50m, 2), new CartItem(2, "Cup", null, 3m, 1)]),
            new Cart("bob", [new CartItem(1, "Mug", null, 9.50m, 5)]),
            new Cart("carol", [new CartItem(2, "Cup", null, 3m, 1)]),
        })
        {
            await _repository.UpdateAsync(cart.Key, _ => cart, Ct);
        }
    }

    private static Func<Cart, bool> Rename(string name, decimal price) => cart => cart.UpdateItem(1, name, price, null);

    [Fact]
    public async Task UpdateCartsWithItem_ChangesAndStoresOnlyTheCartsThatHoldTheProduct()
    {
        await GivenCartsAsync();

        var changed = await _repository.UpdateCartsWithItemAsync(1, 1, Rename("Big mug", 12m), Ct);

        Assert.Equal(2, changed);
        Assert.Equal(("Big mug", 12m, 2), Line(await _repository.GetAsync("alice", Ct), 1));
        Assert.Equal(("Big mug", 12m, 5), Line(await _repository.GetAsync("bob", Ct), 1));
        Assert.Equal(("Cup", 3m, 1), Line(await _repository.GetAsync("carol", Ct), 2));
    }

    [Fact]
    public async Task UpdateCartsWithItem_RemembersTheVersion_SoADuplicateOrOlderOneIsSkipped()
    {
        await GivenCartsAsync();
        await _repository.UpdateCartsWithItemAsync(1, 5, Rename("v5", 15m), Ct);

        Assert.Null(await _repository.UpdateCartsWithItemAsync(1, 5, Rename("v5 again", 1m), Ct));
        Assert.Null(await _repository.UpdateCartsWithItemAsync(1, 4, Rename("v4", 14m), Ct));
        Assert.Equal(1, await _repository.UpdateCartsWithItemAsync(1, 6, cart => cart.Key == "bob" && cart.UpdateItem(1, "v6", 16m, null), Ct));

        Assert.Equal("v5", Line(await _repository.GetAsync("alice", Ct), 1).Name);
        Assert.Equal("v6", Line(await _repository.GetAsync("bob", Ct), 1).Name);
    }

    [Fact]
    public async Task UpdateCartsWithItem_WhenOneCartFails_RollsBackEveryCartAndTheVersion()
    {
        await GivenCartsAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => _repository.UpdateCartsWithItemAsync(
            1,
            1,
            cart => cart.Key == "bob" ? throw new InvalidOperationException("disk full") : cart.UpdateItem(1, "Half done", 1m, null),
            Ct));

        Assert.Equal("Mug", Line(await _repository.GetAsync("alice", Ct), 1).Name);
        Assert.Equal("Mug", Line(await _repository.GetAsync("bob", Ct), 1).Name);

        // The version was not stored either, so the redelivered event is applied in full.
        Assert.Equal(2, await _repository.UpdateCartsWithItemAsync(1, 1, Rename("Retried", 11m), Ct));
    }

    [Fact]
    public async Task UpdateCartsWithItem_SurvivesAReopenOfTheDatabase()
    {
        await GivenCartsAsync();
        await _repository.UpdateCartsWithItemAsync(1, 3, Rename("Stored", 13m), Ct);
        _provider.Dispose();

        using var reopened = new ServiceCollection().AddCartInfrastructure(_database.ConnectionString).BuildServiceProvider();
        var repository = reopened.GetRequiredService<ICartRepository>();

        Assert.Equal("Stored", Line(await repository.GetAsync("bob", Ct), 1).Name);
        Assert.Null(await repository.UpdateCartsWithItemAsync(1, 3, Rename("Duplicate after restart", 1m), Ct));
    }

    private static (string Name, decimal Price, int Quantity) Line(Cart? cart, int itemId)
    {
        var line = Assert.Single(cart!.Items, i => i.Id == itemId);
        return (line.Name, line.Price, line.Quantity);
    }
}
