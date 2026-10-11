namespace Shop.Contracts;

public sealed record ProductInfo(Guid Id, string Name, decimal Price, bool IsActive);

/// <summary>Synchronous query contract of the Catalog module (in a distributed setup: an HTTP/gRPC client).</summary>
public interface IProductCatalog
{
    Task<ProductInfo?> FindAsync(Guid productId, CancellationToken cancellationToken);
}
