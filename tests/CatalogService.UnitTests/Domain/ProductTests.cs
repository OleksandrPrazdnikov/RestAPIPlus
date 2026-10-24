using CatalogService.Domain.Entities;
using CatalogService.Domain.Exceptions;

namespace CatalogService.UnitTests.Domain;

public class ProductTests
{
    private static Product Create(
        string name = "Mug",
        string? description = null,
        Uri? image = null,
        int categoryId = 1,
        decimal price = 9.50m,
        int amount = 1) =>
        new(name, description, image, categoryId, price, amount);

    [Fact]
    public void Constructor_WithValidData_SetsAllValues()
    {
        var image = new Uri("https://cdn.example.com/mug.png");

        var product = Create("  Mug ", "<p>Ceramic <b>mug</b></p>", image, categoryId: 4, price: 9.50m, amount: 12);

        Assert.Equal("Mug", product.Name);
        Assert.Equal("<p>Ceramic <b>mug</b></p>", product.Description);
        Assert.Equal(image, product.Image);
        Assert.Equal(4, product.CategoryId);
        Assert.Equal(9.50m, product.Price);
        Assert.Equal(12, product.Amount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_WithoutName_Throws(string name) =>
        Assert.Throws<ValidationFailedException>(() => Create(name: name));

    [Fact]
    public void Constructor_NameLongerThanMax_Throws() =>
        Assert.Throws<ValidationFailedException>(() => Create(name: new string('a', 51)));

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void Constructor_WithNonPositiveAmount_Throws(int amount) =>
        Assert.Throws<ValidationFailedException>(() => Create(amount: amount));

    [Fact]
    public void Constructor_WithNegativePrice_Throws() =>
        Assert.Throws<ValidationFailedException>(() => Create(price: -0.01m));

    [Fact]
    public void Constructor_WithPriceMoreAccurateThanCents_Throws() =>
        Assert.Throws<ValidationFailedException>(() => Create(price: 1.005m));

    [Fact]
    public void Constructor_WithZeroPrice_IsAccepted() =>
        Assert.Equal(0m, Create(price: 0m).Price);

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Constructor_WithInvalidCategoryId_Throws(int categoryId) =>
        Assert.Throws<ValidationFailedException>(() => Create(categoryId: categoryId));

    [Fact]
    public void Update_WithInvalidData_LeavesProductUnchanged()
    {
        var product = Create(price: 5m, amount: 2);

        Assert.Throws<ValidationFailedException>(() => product.Update("Other", null, null, 1, 7m, amount: 0));

        Assert.Equal("Mug", product.Name);
        Assert.Equal(5m, product.Price);
        Assert.Equal(2, product.Amount);
    }
}
