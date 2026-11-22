using CatalogService.Domain.Events;

namespace CatalogService.Domain.Entities;

public sealed class Product
{
    public const int NameMaxLength = Rules.NameMaxLength;

    private readonly List<IDomainEvent> _domainEvents = [];

    // Required by EF Core to materialize the entity.
    private Product()
    {
        Name = string.Empty;
    }

    public Product(string name, string? description, Uri? image, int categoryId, decimal price, int amount)
        : this()
    {
        _ = Apply(name, description, image, categoryId, price, amount);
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

    /// <summary>Events raised since the product was loaded; persistence publishes them when it saves the product.</summary>
    public IReadOnlyList<IDomainEvent> DomainEvents => _domainEvents;

    /// <summary>
    /// Replaces the values of the product and increments <see cref="Version"/>. When at least one value differs
    /// from the stored one, raises <see cref="ProductChanged"/> so other services (the cart) learn about it.
    /// </summary>
    public void Update(string name, string? description, Uri? image, int categoryId, decimal price, int amount)
    {
        if (Apply(name, description, image, categoryId, price, amount)
            && !_domainEvents.OfType<ProductChanged>().Any())
        {
            _domainEvents.Add(new ProductChanged(this));
        }

        Version++;
    }

    /// <summary>Called by persistence after the events were stored.</summary>
    public void ClearDomainEvents() => _domainEvents.Clear();

    /// <returns><see langword="true"/> when any value changed.</returns>
    private bool Apply(string name, string? description, Uri? image, int categoryId, decimal price, int amount)
    {
        var validName = Rules.Name(name);
        var validImage = Rules.Image(image);
        var validCategoryId = Rules.ReferenceId(categoryId, "Category")!.Value;
        var validPrice = Rules.Price(price);
        var validAmount = Rules.Amount(amount);

        var changed = !string.Equals(Name, validName, StringComparison.Ordinal)
            || !string.Equals(Description, description, StringComparison.Ordinal)
            || Image != validImage
            || CategoryId != validCategoryId
            || Price != validPrice
            || Amount != validAmount;

        Name = validName;
        Description = description;
        Image = validImage;
        CategoryId = validCategoryId;
        Price = validPrice;
        Amount = validAmount;
        return changed;
    }
}
