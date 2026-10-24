using CatalogService.Domain.Entities;
using CatalogService.Domain.Exceptions;

namespace CatalogService.UnitTests.Domain;

public class CategoryTests
{
    [Fact]
    public void Constructor_WithValidData_TrimsNameAndKeepsOptionalValues()
    {
        var image = new Uri("https://cdn.example.com/c.png");

        var category = new Category("  Books  ", image, parentId: 3);

        Assert.Equal("Books", category.Name);
        Assert.Equal(image, category.Image);
        Assert.Equal(3, category.ParentId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_WithoutName_Throws(string? name) =>
        Assert.Throws<ValidationFailedException>(() => new Category(name!, null, null));

    [Fact]
    public void Constructor_NameOfMaxLength_IsAccepted() =>
        Assert.Equal(50, new Category(new string('a', 50), null, null).Name.Length);

    [Fact]
    public void Constructor_NameLongerThanMax_Throws() =>
        Assert.Throws<ValidationFailedException>(() => new Category(new string('a', 51), null, null));

    [Theory]
    [InlineData("/relative/image.png")]
    [InlineData("ftp://example.com/image.png")]
    public void Constructor_WithNonHttpImage_Throws(string url) =>
        Assert.Throws<ValidationFailedException>(() => new Category("Books", new Uri(url, UriKind.RelativeOrAbsolute), null));

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Constructor_WithNonPositiveParentId_Throws(int parentId) =>
        Assert.Throws<ValidationFailedException>(() => new Category("Books", null, parentId));

    [Fact]
    public void Update_WithInvalidData_LeavesCategoryUnchanged()
    {
        var category = new Category("Books", null, parentId: 1);

        Assert.Throws<ValidationFailedException>(() => category.Update("New name", null, parentId: -5));

        Assert.Equal("Books", category.Name);
        Assert.Equal(1, category.ParentId);
    }
}
