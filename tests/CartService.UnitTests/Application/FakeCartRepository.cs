using CartService.Application.Abstractions;
using CartService.Domain.Entities;

namespace CartService.UnitTests.Application;

/// <summary>An in-memory repository that honours the contract of <see cref="ICartRepository.UpdateAsync"/>: all or nothing.</summary>
internal sealed class FakeCartRepository : ICartRepository
{
    private readonly Dictionary<string, Cart> _carts = [];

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
}
