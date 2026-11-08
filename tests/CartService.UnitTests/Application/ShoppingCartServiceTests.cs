using CartService.Application.Abstractions;
using CartService.Application.Exceptions;
using CartService.Application.Services;
using CartService.Domain.Entities;
using CartService.Domain.Exceptions;

namespace CartService.UnitTests.Application;

public class ShoppingCartServiceTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private readonly FakeCartRepository _carts = new();

    private ShoppingCartService Service() => new(_carts);

    private static CartItemRequest Request(int id = 1, int quantity = 1) => new(id, "Mug", 9.50m, quantity);

    [Fact]
    public async Task GetAsync_ReturnsWhatTheRepositoryHas()
    {
        var cart = new Cart("alice");
        _carts.With(cart);

        Assert.Same(cart, await Service().GetAsync("alice", Ct));
        Assert.Null(await Service().GetAsync("bob", Ct));
    }

    [Fact]
    public async Task AddItemAsync_UnknownKey_CreatesTheCart()
    {
        var line = await Service().AddItemAsync("alice", Request(7, quantity: 2), Ct);

        Assert.Equal(7, line.Id);
        var cart = Assert.IsType<Cart>(_carts["alice"]);
        Assert.Equal(2, Assert.Single(cart.Items).Quantity);
    }

    [Fact]
    public async Task AddItemAsync_ExistingCart_SumsTheQuantityOfTheSameItem()
    {
        _carts.With(new Cart("alice", [new CartItem(1, "Mug", null, 9.50m, 2)]));

        var line = await Service().AddItemAsync("alice", Request(1, quantity: 3), Ct);

        Assert.Equal(5, line.Quantity);
        Assert.Equal(5, Assert.Single(_carts["alice"]!.Items).Quantity);
    }

    [Fact]
    public async Task AddItemAsync_InvalidItem_FailsBeforeTouchingTheRepository()
    {
        await Assert.ThrowsAsync<ValidationFailedException>(() => Service().AddItemAsync("alice", Request(quantity: 0), Ct));

        Assert.Equal(0, _carts.Updates);
    }

    [Fact]
    public async Task AddItemAsync_InvalidKey_StoresNothing()
    {
        await Assert.ThrowsAsync<ValidationFailedException>(() => Service().AddItemAsync(" ", Request(), Ct));

        Assert.Null(_carts[" "]);
    }

    [Fact]
    public async Task RemoveItemAsync_ExistingItem_IsRemoved()
    {
        _carts.With(new Cart("alice", [new CartItem(1, "Mug", null, 1m, 1), new CartItem(2, "Cup", null, 1m, 1)]));

        await Service().RemoveItemAsync("alice", 1, Ct);

        Assert.Equal(2, Assert.Single(_carts["alice"]!.Items).Id);
    }

    [Fact]
    public async Task RemoveItemAsync_UnknownCart_ThrowsNotFoundAndCreatesNothing()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => Service().RemoveItemAsync("alice", 1, Ct));

        Assert.Null(_carts["alice"]);
    }

    [Fact]
    public async Task RemoveItemAsync_ItemNotInCart_ThrowsNotFoundAndLeavesTheCartAlone()
    {
        _carts.With(new Cart("alice", [new CartItem(1, "Mug", null, 1m, 1)]));

        await Assert.ThrowsAsync<NotFoundException>(() => Service().RemoveItemAsync("alice", 99, Ct));

        Assert.Single(_carts["alice"]!.Items);
    }

    public class WithCatalog
    {
        private static readonly CancellationToken Ct = CancellationToken.None;

        private readonly FakeCartRepository _carts = new();
        private readonly FakeCatalogClient _catalog = new FakeCatalogClient()
            .With(new CatalogProduct(1, "Mug (catalog)", 12.00m, new Uri("https://cdn.example.com/mug.png")));

        private ShoppingCartService Service() => new(_carts, _catalog);

        [Fact]
        public async Task AddItemAsync_TakesNamePriceAndImageFromTheCatalog()
        {
            var line = await Service().AddItemAsync("alice", new CartItemRequest(1, "Cheap mug", 0.01m, 2), Ct);

            Assert.Equal("Mug (catalog)", line.Name);
            Assert.Equal(12.00m, line.Price);
            Assert.Equal(new Uri("https://cdn.example.com/mug.png"), line.Image);
            Assert.Equal(2, line.Quantity);
            Assert.Equal(12.00m, Assert.Single(_carts["alice"]!.Items).Price);
        }

        [Fact]
        public async Task AddItemAsync_ProductUnknownToTheCatalog_FailsValidationAndStoresNothing()
        {
            await Assert.ThrowsAsync<ValidationFailedException>(() =>
                Service().AddItemAsync("alice", new CartItemRequest(99, "Ghost", 1m, 1), Ct));

            Assert.Null(_carts["alice"]);
        }

        [Fact]
        public async Task AddItemAsync_MalformedRequest_DoesNotCallTheCatalog()
        {
            await Assert.ThrowsAsync<ValidationFailedException>(() =>
                Service().AddItemAsync("alice", new CartItemRequest(1, "Mug", 1m, 0), Ct));

            Assert.Equal(0, _catalog.Calls);
        }

        [Fact]
        public async Task AddItemAsync_SameItemAgain_KeepsTheCatalogPriceAndSumsTheQuantity()
        {
            await Service().AddItemAsync("alice", new CartItemRequest(1, "Mug", 1m, 2), Ct);

            var line = await Service().AddItemAsync("alice", new CartItemRequest(1, "Mug", 5m, 3), Ct);

            Assert.Equal(5, line.Quantity);
            Assert.Equal(12.00m, line.Price);
        }
    }
}
