using CatalogService.Domain.Entities;
using CatalogService.Domain.Exceptions;

namespace CatalogService.UnitTests.Domain;

public class VersionTests
{
    [Fact]
    public void NewEntities_StartAtVersionZero()
    {
        Assert.Equal(0, new Category("Books", null, null).Version);
        Assert.Equal(0, new Product("Mug", null, null, 1, 1m, 1).Version);
    }

    [Fact]
    public void Update_BumpsTheVersionOnEverySuccessfulChange()
    {
        var category = new Category("Books", null, null);
        var product = new Product("Mug", null, null, 1, 1m, 1);

        category.Update("Novels", null, null);
        category.Update("Poems", null, null);
        product.Update("Cup", null, null, 1, 2m, 2);

        Assert.Equal(2, category.Version);
        Assert.Equal(1, product.Version);
    }

    [Fact]
    public void Update_Rejected_KeepsTheVersion()
    {
        var category = new Category("Books", null, null);
        var product = new Product("Mug", null, null, 1, 1m, 1);

        Assert.Throws<ValidationFailedException>(() => category.Update(string.Empty, null, null));
        Assert.Throws<ValidationFailedException>(() => product.Update("Mug", null, null, 1, -1m, 1));

        Assert.Equal(0, category.Version);
        Assert.Equal(0, product.Version);
    }
}
