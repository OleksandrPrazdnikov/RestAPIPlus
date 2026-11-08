using CartService.Application.Abstractions;
using CartService.Application.Exceptions;
using CartService.Application.Services;
using CartService.Domain.Entities;
using CartService.Domain.Exceptions;
using NSubstitute;

namespace CartService.UnitTests.Application;

public class ShoppingCartServiceTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private readonly ICartRepository _carts = Substitute.For<ICartRepository>();
    private readonly ShoppingCartService _service;

    public ShoppingCartServiceTests() => _service = new ShoppingCartService(_carts);

    private static CartItemRequest Request(int id = 1, int quantity = 1) => new(id, "Mug", 9.50m, quantity);

    [Fact]
    public async Task GetAsync_ReturnsWhatTheRepositoryHas()
    {
        var cart = new Cart("alice");
        _carts.GetAsync("alice", Ct).Returns(cart);

        Assert.Same(cart, await _service.GetAsync("alice", Ct));
        Assert.Null(await _service.GetAsync("bob", Ct));
    }

    [Fact]
    public async Task AddItemAsync_UnknownKey_CreatesTheCart()
    {
        _carts.GetAsync("alice", Ct).Returns((Cart?)null);

        var line = await _service.AddItemAsync("alice", Request(7, quantity: 2), Ct);

        Assert.Equal(7, line.Id);
        await _carts.Received(1).SaveAsync(
            Arg.Is<Cart>(c => c.Key == "alice" && c.Items.Count == 1 && c.Items[0].Quantity == 2), Ct);
    }

    [Fact]
    public async Task AddItemAsync_ExistingCart_SumsTheQuantityOfTheSameItem()
    {
        _carts.GetAsync("alice", Ct).Returns(new Cart("alice", [new CartItem(1, "Mug", null, 9.50m, 2)]));

        var line = await _service.AddItemAsync("alice", Request(1, quantity: 3), Ct);

        Assert.Equal(5, line.Quantity);
        await _carts.Received(1).SaveAsync(Arg.Is<Cart>(c => c.Items.Single().Quantity == 5), Ct);
    }

    [Fact]
    public async Task AddItemAsync_InvalidItem_FailsBeforeTouchingTheRepository()
    {
        await Assert.ThrowsAsync<ValidationFailedException>(() => _service.AddItemAsync("alice", Request(quantity: 0), Ct));

        await _carts.DidNotReceiveWithAnyArgs().GetAsync(default!, default);
        await _carts.DidNotReceiveWithAnyArgs().SaveAsync(default!, default);
    }

    [Fact]
    public async Task AddItemAsync_InvalidKey_StoresNothing()
    {
        _carts.GetAsync(" ", Ct).Returns((Cart?)null);

        await Assert.ThrowsAsync<ValidationFailedException>(() => _service.AddItemAsync(" ", Request(), Ct));

        await _carts.DidNotReceiveWithAnyArgs().SaveAsync(default!, default);
    }

    [Fact]
    public async Task RemoveItemAsync_ExistingItem_IsRemovedAndSaved()
    {
        _carts.GetAsync("alice", Ct).Returns(new Cart("alice", [new CartItem(1, "Mug", null, 1m, 1), new CartItem(2, "Cup", null, 1m, 1)]));

        await _service.RemoveItemAsync("alice", 1, Ct);

        await _carts.Received(1).SaveAsync(Arg.Is<Cart>(c => c.Items.Count == 1 && c.Items[0].Id == 2), Ct);
    }

    [Fact]
    public async Task RemoveItemAsync_UnknownCart_ThrowsNotFound()
    {
        _carts.GetAsync("alice", Ct).Returns((Cart?)null);

        await Assert.ThrowsAsync<NotFoundException>(() => _service.RemoveItemAsync("alice", 1, Ct));

        await _carts.DidNotReceiveWithAnyArgs().SaveAsync(default!, default);
    }

    [Fact]
    public async Task RemoveItemAsync_ItemNotInCart_ThrowsNotFoundAndSavesNothing()
    {
        _carts.GetAsync("alice", Ct).Returns(new Cart("alice", [new CartItem(1, "Mug", null, 1m, 1)]));

        await Assert.ThrowsAsync<NotFoundException>(() => _service.RemoveItemAsync("alice", 99, Ct));

        await _carts.DidNotReceiveWithAnyArgs().SaveAsync(default!, default);
    }
}
