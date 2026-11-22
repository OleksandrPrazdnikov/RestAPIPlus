using CartService.Domain.Entities;
using LiteDB;

namespace CartService.Infrastructure.Persistence;

/// <summary>How a cart is stored: one document per cart with its lines embedded. Kept apart from the domain entity, which has no public setters.</summary>
internal sealed class CartDocument
{
    [BsonId]
    public string Key { get; set; } = string.Empty;

    public List<CartItemDocument> Items { get; set; } = [];

    public static CartDocument From(Cart cart) => new()
    {
        Key = cart.Key,
        Items = [.. cart.Items.Select(CartItemDocument.From)],
    };

    public Cart ToCart() => new(Key, Items.Select(i => i.ToItem()));
}

internal sealed class CartItemDocument
{
    public int ItemId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? Image { get; set; }

    public decimal Price { get; set; }

    public int Quantity { get; set; }

    public static CartItemDocument From(CartItem item) => new()
    {
        ItemId = item.Id,
        Name = item.Name,
        Image = item.Image?.ToString(),
        Price = item.Price,
        Quantity = item.Quantity,
    };

    public CartItem ToItem() =>
        new(ItemId, Name, Image is null ? null : new Uri(Image), Price, Quantity);
}

/// <summary>The newest catalog version of a product that the carts were updated to.</summary>
internal sealed class ProductVersionDocument
{
    [BsonId]
    public int ProductId { get; set; }

    public int Version { get; set; }
}
