using CartService.Domain.Entities;
using CartService.Domain.Exceptions;

namespace CartService.UnitTests.Domain;

public class CartItemTests
{
    [Fact]
    public void Constructor_ValidValues_AreKept()
    {
        var image = new Uri("https://cdn.example.com/mug.png");

        var item = new CartItem(5, "  Mug  ", image, 9.50m, 3);

        Assert.Equal(5, item.Id);
        Assert.Equal("Mug", item.Name);
        Assert.Equal(image, item.Image);
        Assert.Equal(9.50m, item.Price);
        Assert.Equal(3, item.Quantity);
    }

    [Theory]
    [InlineData(0, "Mug", 1, 1)]
    [InlineData(-1, "Mug", 1, 1)]
    [InlineData(1, "", 1, 1)]
    [InlineData(1, "   ", 1, 1)]
    [InlineData(1, "Mug", -0.01, 1)]
    [InlineData(1, "Mug", 1.001, 1)]
    [InlineData(1, "Mug", 1, 0)]
    [InlineData(1, "Mug", 1, -5)]
    public void Constructor_InvalidValues_Throw(int id, string name, double price, int quantity) =>
        Assert.Throws<ValidationFailedException>(() => new CartItem(id, name, null, (decimal)price, quantity));

    [Fact]
    public void Constructor_NameLongerThanTheLimit_Throws() =>
        Assert.Throws<ValidationFailedException>(() => new CartItem(1, new string('n', CartItem.NameMaxLength + 1), null, 1m, 1));

    [Theory]
    [InlineData("/relative/path.png")]
    [InlineData("ftp://example.com/a.png")]
    public void Constructor_NonHttpImage_Throws(string image) =>
        Assert.Throws<ValidationFailedException>(() => new CartItem(1, "Mug", new Uri(image, UriKind.RelativeOrAbsolute), 1m, 1));

    [Fact]
    public void Constructor_FreeItem_IsAllowed() =>
        Assert.Equal(0m, new CartItem(1, "Gift", null, 0m, 1).Price);
}
