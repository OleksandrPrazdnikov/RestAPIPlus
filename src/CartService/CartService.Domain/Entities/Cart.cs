using CartService.Domain.Exceptions;

namespace CartService.Domain.Entities;

public sealed class Cart
{
    public const int KeyMaxLength = Rules.KeyMaxLength;

    private readonly List<CartItem> _items;

    public Cart(string key)
        : this(key, [])
    {
    }

    /// <summary>Also used to rebuild a stored cart; the invariants are checked again.</summary>
    public Cart(string key, IEnumerable<CartItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        Key = Rules.Key(key);
        _items = [.. items];
        if (_items.Select(i => i.Id).Distinct().Count() != _items.Count)
        {
            throw new ValidationFailedException("A cart cannot contain the same item twice.");
        }
    }

    public string Key { get; }

    public IReadOnlyList<CartItem> Items => _items;

    /// <summary>
    /// Adds the item. When the cart already holds an item with the same id, the quantities are summed,
    /// the name and price of the new item replace the old ones, and so does the image unless the new item has none.
    /// Returns the resulting line.
    /// </summary>
    public CartItem AddItem(CartItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        var index = _items.FindIndex(i => i.Id == item.Id);
        if (index < 0)
        {
            _items.Add(item);
            return item;
        }

        var merged = item.MergedWith(_items[index]);
        _items[index] = merged;
        return merged;
    }

    /// <summary>Removes the item with the given id; returns <see langword="false"/> when the cart has no such item.</summary>
    public bool RemoveItem(int itemId) => _items.RemoveAll(i => i.Id == itemId) > 0;
}
