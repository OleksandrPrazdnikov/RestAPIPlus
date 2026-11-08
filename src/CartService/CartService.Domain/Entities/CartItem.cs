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

    internal CartItem WithQuantity(long quantity) => new(Id, Name, Image, Price, Rules.Quantity(quantity));
}
