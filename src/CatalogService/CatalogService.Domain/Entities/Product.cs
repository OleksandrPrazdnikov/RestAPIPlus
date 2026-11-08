namespace CatalogService.Domain.Entities;

public sealed class Product
{
    public const int NameMaxLength = Rules.NameMaxLength;

    // Required by EF Core to materialize the entity.
    private Product()
    {
        Name = string.Empty;
    }

    public Product(string name, string? description, Uri? image, int categoryId, decimal price, int amount)
        : this()
    {
        Apply(name, description, image, categoryId, price, amount);
    }

    public int Id { get; private set; }

    public string Name { get; private set; }

    /// <summary>Free text that may contain HTML; it is stored as is and must be sanitized by whoever renders it.</summary>
    public string? Description { get; private set; }

    public Uri? Image { get; private set; }

    public int CategoryId { get; private set; }

    public decimal Price { get; private set; }

    public int Amount { get; private set; }

    /// <summary>Starts at 0 and grows with every update; it detects that someone else changed the product in the meantime.</summary>
    public int Version { get; private set; }

    public void Update(string name, string? description, Uri? image, int categoryId, decimal price, int amount)
    {
        Apply(name, description, image, categoryId, price, amount);
        Version++;
    }

    private void Apply(string name, string? description, Uri? image, int categoryId, decimal price, int amount)
    {
        var validName = Rules.Name(name);
        var validImage = Rules.Image(image);
        var validCategoryId = Rules.ReferenceId(categoryId, "Category")!.Value;
        var validPrice = Rules.Price(price);
        var validAmount = Rules.Amount(amount);

        Name = validName;
        Description = description;
        Image = validImage;
        CategoryId = validCategoryId;
        Price = validPrice;
        Amount = validAmount;
    }
}
