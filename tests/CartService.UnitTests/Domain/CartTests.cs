using CartService.Domain.Entities;
using CartService.Domain.Exceptions;

namespace CartService.UnitTests.Domain;

public class CartTests
{
    private static CartItem Item(int id = 1, int quantity = 1, string name = "Mug", decimal price = 9.50m) =>
        new(id, name, null, price, quantity);

    [Fact]
    public void NewCart_IsEmpty()
    {
        var cart = new Cart("alice");

        Assert.Equal("alice", cart.Key);
        Assert.Empty(cart.Items);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_RejectsMissingKey(string key) =>
        Assert.Throws<ValidationFailedException>(() => new Cart(key));

    [Fact]
    public void Constructor_RejectsTooLongKey() =>
        Assert.Throws<ValidationFailedException>(() => new Cart(new string('k', Cart.KeyMaxLength + 1)));

    [Fact]
    public void Key_IsKeptExactlyAsGiven() =>
        Assert.Equal(" a b ", new Cart(" a b ").Key);

    [Fact]
    public void Constructor_RejectsDuplicateItems() =>
        Assert.Throws<ValidationFailedException>(() => new Cart("alice", [Item(1), Item(1)]));

    [Fact]
    public void AddItem_NewItem_IsAppended()
    {
        var cart = new Cart("alice");

        var line = cart.AddItem(Item(7, quantity: 2));

        Assert.Equal(7, line.Id);
        Assert.Single(cart.Items);
        Assert.Equal(2, cart.Items[0].Quantity);
    }

    [Fact]
    public void AddItem_SameId_SumsQuantitiesAndTakesTheNewDetails()
    {
        var cart = new Cart("alice", [Item(1, quantity: 2, name: "Old", price: 1m)]);

        var line = cart.AddItem(Item(1, quantity: 3, name: "New", price: 2m));

        var stored = Assert.Single(cart.Items);
        Assert.Equal(line, stored);
        Assert.Equal(5, stored.Quantity);
        Assert.Equal("New", stored.Name);
        Assert.Equal(2m, stored.Price);
    }

    [Fact]
    public void AddItem_SameIdWithoutImage_KeepsTheStoredImage()
    {
        var image = new Uri("https://cdn.example.com/mug.png");
        var cart = new Cart("alice", [new CartItem(1, "Mug", image, 9.50m, 1)]);

        var line = cart.AddItem(new CartItem(1, "Mug", null, 9.50m, 1));

        Assert.Equal(image, line.Image);
        Assert.Equal(image, cart.Items[0].Image);
    }

    [Fact]
    public void AddItem_SameIdWithImage_ReplacesTheStoredImage()
    {
        var cart = new Cart("alice", [new CartItem(1, "Mug", new Uri("https://cdn.example.com/old.png"), 9.50m, 1)]);
        var replacement = new Uri("https://cdn.example.com/new.png");

        var line = cart.AddItem(new CartItem(1, "Mug", replacement, 9.50m, 1));

        Assert.Equal(replacement, line.Image);
    }

    [Fact]
    public void AddItem_QuantityOverflow_FailsAndKeepsTheLine()
    {
        var cart = new Cart("alice", [Item(1, quantity: int.MaxValue)]);

        Assert.Throws<ValidationFailedException>(() => cart.AddItem(Item(1, quantity: 1)));

        Assert.Equal(int.MaxValue, cart.Items[0].Quantity);
    }

    [Fact]
    public void RemoveItem_RemovesOnlyTheRequestedItem()
    {
        var cart = new Cart("alice", [Item(1), Item(2)]);

        Assert.True(cart.RemoveItem(1));

        Assert.Equal([2], cart.Items.Select(i => i.Id));
    }

    [Fact]
    public void RemoveItem_UnknownItem_ReturnsFalse()
    {
        var cart = new Cart("alice", [Item(1)]);

        Assert.False(cart.RemoveItem(99));
        Assert.Single(cart.Items);
    }
}
