namespace CartService.Domain.Entities;

/// <summary>A line of a cart. Immutable: changing a line means replacing it, see <see cref="Cart.AddItem"/>.</summary>
public sealed class CartItem
{
    public const int NameMaxLength = Rules.NameMaxLength;

    public CartItem(int id, string name, Uri? image, decimal price, int quantity)
    {
        Id = Rules.ItemId(id);
        Name = Rules.Name(name);
        Image = Rules.Image(image);
        Price = Rules.Price(price);
        Quantity = Rules.Quantity(quantity);
    }

    /// <summary>Identifier of the item in the catalog.</summary>
    public int Id { get; }

    public string Name { get; }

    public Uri? Image { get; }

    public decimal Price { get; }

    public int Quantity { get; }

    /// <summary>This item added on top of <paramref name="existing"/>: quantities are summed, a missing image is taken over.</summary>
    internal CartItem MergedWith(CartItem existing) =>
        new(Id, Name, Image ?? existing.Image, Price, Rules.Quantity((long)existing.Quantity + Quantity));

    /// <summary>The same line with new catalog data: name, price and image are replaced, the quantity is kept.</summary>
    internal CartItem WithProductData(string name, decimal price, Uri? image) =>
        new(Id, name, image, price, Quantity);

    internal bool HasSameProductData(CartItem other) =>
        string.Equals(Name, other.Name, StringComparison.Ordinal) && Price == other.Price && Image == other.Image;
}
