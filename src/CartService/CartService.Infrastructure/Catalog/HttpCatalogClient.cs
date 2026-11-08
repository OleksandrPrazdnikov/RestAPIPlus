using System.Net;
using System.Net.Http.Json;
using CartService.Application.Abstractions;
using CartService.Application.Exceptions;

namespace CartService.Infrastructure.Catalog;

/// <summary>Asks the Catalog Service over HTTP (<c>GET /api/v1/products/{id}</c>).</summary>
internal sealed class HttpCatalogClient(HttpClient http) : ICatalogClient
{
    public async Task<CatalogProduct?> GetProductAsync(int id, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.GetAsync(new Uri($"api/v1/products/{id}", UriKind.Relative), cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            response.EnsureSuccessStatusCode();
            var product = await response.Content.ReadFromJsonAsync<ProductDto>(cancellationToken).ConfigureAwait(false)
                ?? throw new CatalogUnavailableException("The catalog returned an empty answer.");
            return new CatalogProduct(product.Id, product.Name, product.Price, product.Image);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException
            && !cancellationToken.IsCancellationRequested)
        {
            throw new CatalogUnavailableException("The catalog could not be reached or gave an unusable answer.", ex);
        }
    }

    private sealed record ProductDto(int Id, string Name, decimal Price, Uri? Image);
}
