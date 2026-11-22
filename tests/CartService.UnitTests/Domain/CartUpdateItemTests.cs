using CartService.Domain.Entities;
using CartService.Domain.Exceptions;

namespace CartService.UnitTests.Domain;

public class CartUpdateItemTests
{
    private static readonly Uri Image = new("https://cdn.example.com/mug.png");

    private static Cart Alice() => new("alice", [new CartItem(1, "Mug", Image, 9.50m, 3), new CartItem(2, "Cup", null, 3m, 1)]);

    [Fact]
    public void UpdateItem_ReplacesNamePriceAndImage_AndKeepsQuantityAndPosition()
    {
        var cart = Alice();
        var newImage = new Uri("https://cdn.example.com/mug-2.png");

        Assert.True(cart.UpdateItem(1, " Big mug ", 12m, newImage));

        var line = cart.Items[0];
        Assert.Equal((1, "Big mug", 12m, newImage, 3), (line.Id, line.Name, line.Price, line.Image, line.Quantity));
        Assert.Equal("Cup", cart.Items[1].Name);
    }

    [Fact]
    public void UpdateItem_CanRemoveTheImage()
    {
        var cart = Alice();

        Assert.True(cart.UpdateItem(1, "Mug", 9.50m, null));

        Assert.Null(cart.Items[0].Image);
    }

    [Fact]
    public void UpdateItem_ThatIsNotInTheCart_ReturnsFalse() =>
        Assert.False(Alice().UpdateItem(42, "Phone", 1m, null));

    [Fact]
    public void UpdateItem_WithTheSameData_ReturnsFalse() =>
        Assert.False(Alice().UpdateItem(1, "Mug", 9.50m, Image));

    [Theory]
    [InlineData("", 1.0)]
    [InlineData("Mug", -1.0)]
    public void UpdateItem_WithInvalidData_ThrowsAndLeavesTheLine(string name, double price)
    {
        var cart = Alice();

        Assert.Throws<ValidationFailedException>(() => cart.UpdateItem(1, name, (decimal)price, null));

        Assert.Equal(("Mug", 9.50m), (cart.Items[0].Name, cart.Items[0].Price));
    }
}
