using CatalogService.Domain.Entities;

namespace CatalogService.Application.Services;

/// <summary>
/// Properties of a product (brand, model, ...). The catalog does not store them yet, so they are hardcoded:
/// every product gets one of a few sample sets, picked by its id, so the same product always has the same properties.
/// </summary>
internal static class ProductProperties
{
    private static readonly IReadOnlyDictionary<string, string>[] Samples =
    [
        new Dictionary<string, string>
        {
            ["brand"] = "Samsung",
            ["model"] = "S10",
            ["color"] = "Prism Black",
            ["storage"] = "128 GB",
        },
        new Dictionary<string, string>
        {
            ["brand"] = "Apple",
            ["model"] = "iPhone 15",
            ["color"] = "Blue",
            ["storage"] = "256 GB",
        },
        new Dictionary<string, string>
        {
            ["brand"] = "Lenovo",
            ["model"] = "ThinkPad X1 Carbon",
            ["cpu"] = "Intel Core Ultra 7",
            ["ram"] = "32 GB",
        },
    ];

    public static IReadOnlyDictionary<string, string> For(Product product) =>
        new Dictionary<string, string>(Samples[product.Id % Samples.Length])
        {
            ["sku"] = $"SKU-{product.Id:D6}",
        };
}
