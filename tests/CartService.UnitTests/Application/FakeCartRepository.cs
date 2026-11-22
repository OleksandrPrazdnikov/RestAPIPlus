using CartService.Application.Abstractions;
using CartService.Domain.Entities;

namespace CartService.UnitTests.Application;

/// <summary>An in-memory repository that honours the contract of <see cref="ICartRepository.UpdateAsync"/>: all or nothing.</summary>
internal sealed class FakeCartRepository : ICartRepository
{
    private readonly Dictionary<string, Cart> _carts = [];
    private readonly Dictionary<int, int> _productVersions = [];

    public int Updates { get; private set; }

    public Cart? this[string key] => _carts.GetValueOrDefault(key);

    public FakeCartRepository With(Cart cart)
    {
        _carts[cart.Key] = cart;
        return this;
    }

    public Task<Cart?> GetAsync(string key, CancellationToken cancellationToken) =>
        Task.FromResult(_carts.GetValueOrDefault(key));

    public Task UpdateAsync(string key, Func<Cart?, Cart> change, CancellationToken cancellationToken)
    {
        _carts[key] = change(_carts.GetValueOrDefault(key));
        Updates++;
        return Task.CompletedTask;
    }

    public Task<int?> UpdateCartsWithItemAsync(int itemId, int productVersion, Func<Cart, bool> change, CancellationToken cancellationToken)
    {
        if (_productVersions.TryGetValue(itemId, out var applied) && applied >= productVersion)
        {
            return Task.FromResult<int?>(null);
        }

        // All or nothing, like the real repository: changes are made on copies and stored only if none fails.
        var copies = _carts.Values
            .Where(c => c.Items.Any(i => i.Id == itemId))
            .Select(c => new Cart(c.Key, c.Items))
            .ToList();
        var changed = copies.Where(change).ToList();
        foreach (var cart in changed)
        {
            _carts[cart.Key] = cart;
        }

        _productVersions[itemId] = productVersion;
        Updates++;
        return Task.FromResult<int?>(changed.Count);
    }
}
