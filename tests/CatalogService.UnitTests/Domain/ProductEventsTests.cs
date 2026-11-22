using CatalogService.Domain.Entities;
using CatalogService.Domain.Events;

namespace CatalogService.UnitTests.Domain;

public class ProductEventsTests
{
    private static Product Create() => new("Mug", "Ceramic", new Uri("https://cdn.example.com/mug.png"), 1, 9.50m, 3);

    [Fact]
    public void NewProduct_RaisesNoEvent() =>
        Assert.Empty(Create().DomainEvents);

    [Theory]
    [InlineData("Big mug", "Ceramic", 9.50, 3, 1)]
    [InlineData("Mug", "Glass", 9.50, 3, 1)]
    [InlineData("Mug", "Ceramic", 12.00, 3, 1)]
    [InlineData("Mug", "Ceramic", 9.50, 7, 1)]
    [InlineData("Mug", "Ceramic", 9.50, 3, 2)]
    public void Update_ThatChangesAValue_RaisesProductChanged(string name, string description, double price, int amount, int categoryId)
    {
        var product = Create();

        product.Update(name, description, product.Image, categoryId, (decimal)price, amount);

        var raised = Assert.IsType<ProductChanged>(Assert.Single(product.DomainEvents));
        Assert.Same(product, raised.Product);
    }

    [Fact]
    public void Update_OfTheImage_RaisesProductChanged()
    {
        var product = Create();

        product.Update(product.Name, product.Description, new Uri("https://cdn.example.com/mug-2.png"), product.CategoryId, product.Price, product.Amount);

        Assert.Single(product.DomainEvents);
    }

    [Fact]
    public void Update_WithTheSameValues_RaisesNothingButStillBumpsTheVersion()
    {
        var product = Create();

        product.Update(" Mug ", product.Description, product.Image, product.CategoryId, product.Price, product.Amount);

        Assert.Empty(product.DomainEvents);
        Assert.Equal(1, product.Version);
    }

    [Fact]
    public void SeveralUpdatesBeforeASave_RaiseOneEvent_TheSnapshotIsReadAtSaveTime()
    {
        var product = Create();

        product.Update("Cup", product.Description, product.Image, product.CategoryId, 5m, product.Amount);
        product.Update("Cup", product.Description, product.Image, product.CategoryId, 6m, product.Amount);

        Assert.Single(product.DomainEvents);
        Assert.Equal(2, product.Version);
    }

    [Fact]
    public void ClearDomainEvents_RemovesThem()
    {
        var product = Create();
        product.Update("Cup", product.Description, product.Image, product.CategoryId, product.Price, product.Amount);

        product.ClearDomainEvents();

        Assert.Empty(product.DomainEvents);
    }
}
