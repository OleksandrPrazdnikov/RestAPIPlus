using CartService.Application.Abstractions;
using CartService.Application.Services;
using CartService.Domain.Entities;
using CartService.Domain.Exceptions;

namespace CartService.UnitTests.Application;

public class ProductChangeHandlerTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly Uri NewImage = new("https://cdn.example.com/mug-2.png");

    private readonly FakeCartRepository _carts = new();

    private ProductChangeHandler Handler() => new(_carts);

    private static ProductChange Change(int version, string name = "Big mug", decimal price = 12.50m) =>
        new(ProductId: 1, version, name, price, NewImage);

    private void GivenCarts() => _carts
        .With(new Cart("alice", [new CartItem(1, "Mug", null, 9.50m, 2), new CartItem(2, "Cup", null, 3m, 1)]))
        .With(new Cart("bob", [new CartItem(1, "Mug", null, 9.50m, 5)]))
        .With(new Cart("carol", [new CartItem(2, "Cup", null, 3m, 1)]));

    [Fact]
    public async Task ApplyAsync_UpdatesTheProductInEveryCartThatHoldsIt_AndKeepsTheQuantities()
    {
        GivenCarts();

        var result = await Handler().ApplyAsync(Change(version: 1), Ct);

        Assert.Equal(new ProductChangeResult(true, 2), result);
        var alice = _carts["alice"]!.Items.Single(i => i.Id == 1);
        Assert.Equal(("Big mug", 12.50m, NewImage, 2), (alice.Name, alice.Price, alice.Image, alice.Quantity));
        Assert.Equal(5, _carts["bob"]!.Items.Single().Quantity);
        Assert.Equal(12.50m, _carts["bob"]!.Items.Single().Price);
    }

    [Fact]
    public async Task ApplyAsync_LeavesOtherItemsAndCartsAlone()
    {
        GivenCarts();

        await Handler().ApplyAsync(Change(version: 1), Ct);

        Assert.Equal("Cup", _carts["alice"]!.Items.Single(i => i.Id == 2).Name);
        Assert.Equal(3m, _carts["carol"]!.Items.Single().Price);
    }

    [Fact]
    public async Task ApplyAsync_TheSameVersionTwice_IsADuplicate_AndChangesNothing()
    {
        GivenCarts();
        await Handler().ApplyAsync(Change(version: 1), Ct);

        var again = await Handler().ApplyAsync(Change(version: 1, name: "Changed again", price: 1m), Ct);

        Assert.Equal(ProductChangeResult.Skipped, again);
        Assert.Equal("Big mug", _carts["bob"]!.Items.Single().Name);
    }

    [Fact]
    public async Task ApplyAsync_AnOlderVersionArrivingLate_DoesNotOverwriteANewerOne()
    {
        GivenCarts();
        await Handler().ApplyAsync(Change(version: 3, name: "Newest", price: 15m), Ct);

        var late = await Handler().ApplyAsync(Change(version: 2, name: "Older", price: 11m), Ct);

        Assert.False(late.Applied);
        Assert.Equal(("Newest", 15m), (_carts["bob"]!.Items.Single().Name, _carts["bob"]!.Items.Single().Price));
    }

    [Fact]
    public async Task ApplyAsync_ProductInNoCart_IsAppliedToNobody_ButRemembered()
    {
        _carts.With(new Cart("carol", [new CartItem(2, "Cup", null, 3m, 1)]));

        Assert.Equal(new ProductChangeResult(true, 0), await Handler().ApplyAsync(Change(version: 4), Ct));
        Assert.False((await Handler().ApplyAsync(Change(version: 4), Ct)).Applied);
    }

    [Fact]
    public async Task ApplyAsync_DataTheCartRejects_ThrowsAndChangesNoCart()
    {
        GivenCarts();

        await Assert.ThrowsAsync<ValidationFailedException>(() => Handler().ApplyAsync(Change(version: 1, price: 1.234m), Ct));

        Assert.Equal(9.50m, _carts["alice"]!.Items.Single(i => i.Id == 1).Price);
        Assert.Equal(9.50m, _carts["bob"]!.Items.Single().Price);
    }
}
