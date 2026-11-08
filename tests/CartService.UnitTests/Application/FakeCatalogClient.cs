using CartService.Application.Abstractions;

namespace CartService.UnitTests.Application;

internal sealed class FakeCatalogClient : ICatalogClient
{
    private readonly Dictionary<int, CatalogProduct> _products = [];

    public int Calls { get; private set; }

    public FakeCatalogClient With(CatalogProduct product)
    {
        _products[product.Id] = product;
        return this;
    }

    public Task<CatalogProduct?> GetProductAsync(int id, CancellationToken cancellationToken)
    {
        Calls++;
        return Task.FromResult(_products.GetValueOrDefault(id));
    }
}
