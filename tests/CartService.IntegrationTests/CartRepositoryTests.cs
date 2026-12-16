using CartService.Application;
using CartService.Application.Abstractions;
using CartService.Domain.Entities;
using CartService.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using RestAPIPlus.Tests;

namespace CartService.IntegrationTests;

/// <summary>The MongoDB repository and the service on top of it, composed through DI as a host would.</summary>
public sealed class CartRepositoryTests : IDisposable
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private readonly TempDatabase _database = new();
    private readonly ServiceProvider _provider;

    public CartRepositoryTests() =>
        _provider = new ServiceCollection()
            .AddCartApplication()
            .AddCartInfrastructure(_database.ConnectionString)
            .BuildServiceProvider(validateScopes: true);

    public void Dispose()
    {
        _provider.Dispose();
        _database.Dispose();
    }

    private static Task Store(ICartRepository repository, Cart cart) =>
        repository.UpdateAsync(cart.Key, _ => cart, Ct);

    [Fact]
    public async Task UpdateAsync_ThenGetAsync_RoundTripsEveryField()
    {
        var repository = _provider.GetRequiredService<ICartRepository>();
        var image = new Uri("https://cdn.example.com/mug.png");
        await Store(repository, new Cart("alice", [new CartItem(1, "Mug", image, 1234567.89m, 3), new CartItem(2, "Cup", null, 0m, 1)]));

        var loaded = await repository.GetAsync("alice", Ct);

        Assert.NotNull(loaded);
        Assert.Equal("alice", loaded.Key);
        Assert.Equal(2, loaded.Items.Count);
        var mug = loaded.Items.Single(i => i.Id == 1);
        Assert.Equal("Mug", mug.Name);
        Assert.Equal(image, mug.Image);
        Assert.Equal(1234567.89m, mug.Price);
        Assert.Equal(3, mug.Quantity);
        Assert.Null(loaded.Items.Single(i => i.Id == 2).Image);
    }

    [Fact]
    public async Task GetAsync_UnknownKey_ReturnsNull() =>
        Assert.Null(await _provider.GetRequiredService<ICartRepository>().GetAsync("nobody", Ct));

    [Fact]
    public async Task UpdateAsync_ExistingKey_ReplacesTheCart()
    {
        var repository = _provider.GetRequiredService<ICartRepository>();
        await Store(repository, new Cart("alice", [new CartItem(1, "Mug", null, 1m, 1)]));

        await Store(repository, new Cart("alice", [new CartItem(2, "Cup", null, 1m, 1)]));

        var loaded = (await repository.GetAsync("alice", Ct))!;
        Assert.Equal([2], loaded.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task UpdateAsync_PassesTheStoredCartToTheChange_OrNullForANewKey()
    {
        var repository = _provider.GetRequiredService<ICartRepository>();
        var seen = new List<int?>();

        await repository.UpdateAsync("alice", cart => { seen.Add(cart?.Items.Count); return new Cart("alice", [new CartItem(1, "Mug", null, 1m, 1)]); }, Ct);
        await repository.UpdateAsync("alice", cart => { seen.Add(cart?.Items.Count); return cart!; }, Ct);

        Assert.Equal<int?[]>([null, 1], [.. seen]);
    }

    [Fact]
    public async Task UpdateAsync_WhenTheChangeThrows_StoresNothing()
    {
        var repository = _provider.GetRequiredService<ICartRepository>();
        await Store(repository, new Cart("alice", [new CartItem(1, "Mug", null, 1m, 1)]));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            repository.UpdateAsync("alice", cart => { cart!.AddItem(new CartItem(2, "Cup", null, 1m, 1)); throw new InvalidOperationException(); }, Ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            repository.UpdateAsync("bob", _ => throw new InvalidOperationException(), Ct));

        Assert.Single((await repository.GetAsync("alice", Ct))!.Items);
        Assert.Null(await repository.GetAsync("bob", Ct));
    }

    [Fact]
    public async Task UpdateAsync_ChangingTheKey_IsRejected()
    {
        var repository = _provider.GetRequiredService<ICartRepository>();

        await Assert.ThrowsAsync<InvalidOperationException>(() => repository.UpdateAsync("alice", _ => new Cart("mallory"), Ct));

        Assert.Null(await repository.GetAsync("mallory", Ct));
    }

    [Fact]
    public async Task UpdateAsync_ConcurrentUpdatesOfOneCart_NeverOverwriteEachOther()
    {
        var repository = _provider.GetRequiredService<ICartRepository>();

        await Parallel.ForEachAsync(
            Enumerable.Range(1, 200),
            new ParallelOptions { MaxDegreeOfParallelism = 16 },
            async (i, ct) => await repository.UpdateAsync(
                "alice",
                cart =>
                {
                    cart ??= new Cart("alice");
                    cart.AddItem(new CartItem(1, "Mug", null, 1m, 1));
                    cart.AddItem(new CartItem(1000 + i, "Unique", null, 1m, 1));
                    return cart;
                },
                ct));

        var loaded = (await repository.GetAsync("alice", Ct))!;
        Assert.Equal(200, loaded.Items.Single(item => item.Id == 1).Quantity);
        Assert.Equal(201, loaded.Items.Count);
    }

    [Fact]
    public async Task Keys_AreCaseSensitiveAndKeptVerbatim()
    {
        var repository = _provider.GetRequiredService<ICartRepository>();
        await Store(repository, new Cart("Alice", [new CartItem(1, "Mug", null, 1m, 1)]));

        Assert.NotNull(await repository.GetAsync("Alice", Ct));
        Assert.Null(await repository.GetAsync("alice", Ct));
    }

    [Fact]
    public async Task Carts_SurviveReopeningTheDatabase()
    {
        await Store(_provider.GetRequiredService<ICartRepository>(), new Cart("alice", [new CartItem(1, "Mug", null, 1m, 1)]));
        await _provider.DisposeAsync();

        await using var reopened = new ServiceCollection().AddCartApplication().AddCartInfrastructure(_database.ConnectionString).BuildServiceProvider();

        Assert.NotNull(await reopened.GetRequiredService<ICartRepository>().GetAsync("alice", Ct));
    }

    [Fact]
    public async Task Service_AddAndRemoveItems_AgainstTheRealStore()
    {
        using var scope = _provider.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<ICartService>();

        await service.AddItemAsync("alice", new CartItemRequest(1, "Mug", 9.50m, 2), Ct);
        await service.AddItemAsync("alice", new CartItemRequest(1, "Mug", 9.50m, 3), Ct);
        await service.AddItemAsync("alice", new CartItemRequest(2, "Cup", 5m, 1), Ct);
        await service.RemoveItemAsync("alice", 2, Ct);

        var cart = (await service.GetAsync("alice", Ct))!;
        var line = Assert.Single(cart.Items);
        Assert.Equal((1, 5), (line.Id, line.Quantity));
    }
}
