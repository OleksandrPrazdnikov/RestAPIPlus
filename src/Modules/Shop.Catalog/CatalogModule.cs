using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Shop.BuildingBlocks;
using Shop.Contracts;

namespace Shop.Catalog;

public sealed class CatalogModule : IModule
{
    public void Register(IServiceCollection services)
    {
        services.AddSingleton<ProductStore>();
        services.AddSingleton<IProductCatalog>(sp => sp.GetRequiredService<ProductStore>());
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/catalog/products").WithTags("Catalog");

        group.MapGet("/", (ProductStore store) => store.List(onlyActive: true)).AllowAnonymous();

        group.MapGet("/{id:guid}", (Guid id, ProductStore store) =>
            store.Get(id) is { } product ? Results.Ok(product) : Results.NotFound()).AllowAnonymous();

        group.MapPost("/", (CreateProductRequest request, ProductStore store) =>
        {
            var product = store.Create(request);
            return Results.Created($"/api/catalog/products/{product.Id}", product);
        }).RequireAuthorization(Roles.BackOffice);
    }
}

internal sealed record CreateProductRequest(string Name, decimal Price);

/// <summary>Catalog's own storage. In production: a separate database/schema owned only by this module.</summary>
internal sealed class ProductStore : IProductCatalog
{
    private readonly ConcurrentDictionary<Guid, ProductInfo> _products = new();

    public ProductStore()
    {
        Create(new CreateProductRequest("Coffee beans 1kg", 24.90m));
        Create(new CreateProductRequest("French press", 39.00m));
        Create(new CreateProductRequest("Ceramic mug", 9.50m));
    }

    public IReadOnlyList<ProductInfo> List(bool onlyActive) =>
        [.. _products.Values.Where(p => !onlyActive || p.IsActive).OrderBy(p => p.Name)];

    public ProductInfo? Get(Guid id) => _products.GetValueOrDefault(id);

    public ProductInfo Create(CreateProductRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            throw new DomainValidationException("Product name is required.");
        }

        if (request.Price <= 0)
        {
            throw new DomainValidationException("Product price must be positive.");
        }

        var product = new ProductInfo(Guid.NewGuid(), request.Name.Trim(), request.Price, IsActive: true);
        _products[product.Id] = product;
        return product;
    }

    public Task<ProductInfo?> FindAsync(Guid productId, CancellationToken cancellationToken) => Task.FromResult(Get(productId));
}
