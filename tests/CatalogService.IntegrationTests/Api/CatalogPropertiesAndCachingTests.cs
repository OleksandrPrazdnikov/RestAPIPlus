using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using CatalogService.Domain.Entities;

namespace CatalogService.IntegrationTests.Api;

/// <summary>The properties of a product, and the one-minute cache of the lists of categories and products.</summary>
public sealed class CatalogPropertiesAndCachingTests(CatalogDatabaseFixture database) : IClassFixture<CatalogDatabaseFixture>, IDisposable
{
    private readonly CatalogApiFactory _factory = new(database.ConnectionString);

    private HttpClient? _client;

    private HttpClient Client => _client ??= _factory.CreateClient();

    public void Dispose()
    {
        _client?.Dispose();
        _factory.Dispose();
    }

    private static Uri Url(string path) => new(path, UriKind.Relative);

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..20];

    private async Task<int> CreateAsync(string url, object body)
    {
        var response = await Client.PostAsJsonAsync(Url(url), body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (int)(await response.Content.ReadFromJsonAsync<JsonObject>())!["id"]!;
    }

    private async Task<int> CreateCategoryAsync() => await CreateAsync("/api/v1/categories", new { name = Unique("cat") });

    private async Task<int> CreateProductAsync(int categoryId) =>
        await CreateAsync("/api/v1/products", new { name = Unique("prod"), categoryId, price = 9.5m, amount = 3 });

    /// <summary>Adds a product behind the API's back, so nothing evicts the cache.</summary>
    private async Task<int> InsertProductDirectlyAsync(int categoryId)
    {
        await using var context = database.CreateContext();
        var product = new Product(Unique("direct"), null, null, categoryId, 1m, 1);
        context.Add(product);
        await context.SaveChangesAsync();
        return product.Id;
    }

    private async Task<int[]> ListProductIdsAsync(int categoryId)
    {
        var page = (await Client.GetFromJsonAsync<JsonObject>(Url($"/api/v1/products?categoryId={categoryId}")))!;
        return [.. page["items"]!.AsArray().Select(p => (int)p!["id"]!)];
    }

    [Fact]
    public async Task Properties_OfAProduct_AreKeyValuePairs()
    {
        var productId = await CreateProductAsync(await CreateCategoryAsync());

        var response = await Client.GetAsync(Url($"/api/v2/products/{productId}/properties"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var properties = (await response.Content.ReadFromJsonAsync<Dictionary<string, string>>())!;
        Assert.True(properties.ContainsKey("brand"));
        Assert.True(properties.ContainsKey("model"));
        Assert.Equal($"SKU-{productId:D6}", properties["sku"]);
        Assert.Equal(properties, await Client.GetFromJsonAsync<Dictionary<string, string>>(Url($"/api/v1/products/{productId}/properties")));
    }

    [Fact]
    public async Task Properties_OfAMissingProduct_Return404()
    {
        var response = await Client.GetAsync(Url("/api/v1/products/999999/properties"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Product_LinksToItsProperties()
    {
        var productId = await CreateProductAsync(await CreateCategoryAsync());

        var product = (await Client.GetFromJsonAsync<JsonObject>(Url($"/api/v1/products/{productId}")))!;

        Assert.Contains(product["links"]!.AsArray(), l => (string)l!["rel"]! == "properties" && (string)l["href"]! == $"/api/v1/products/{productId}/properties");
    }

    [Fact]
    public async Task ProductList_IsServedFromTheCache_UntilTheCatalogChangesThroughTheApi()
    {
        var categoryId = await CreateCategoryAsync();
        var first = await CreateProductAsync(categoryId);
        Assert.Equal([first], await ListProductIdsAsync(categoryId));

        var direct = await InsertProductDirectlyAsync(categoryId);
        Assert.Equal([first], await ListProductIdsAsync(categoryId));

        var third = await CreateProductAsync(categoryId);
        var ids = await ListProductIdsAsync(categoryId);
        Assert.Contains(first, ids);
        Assert.Contains(direct, ids);
        Assert.Contains(third, ids);
    }

    [Fact]
    public async Task ProductList_IsCachedPerQueryString()
    {
        var categoryId = await CreateCategoryAsync();
        var otherCategoryId = await CreateCategoryAsync();
        var product = await CreateProductAsync(categoryId);

        Assert.Equal([product], await ListProductIdsAsync(categoryId));
        Assert.Empty(await ListProductIdsAsync(otherCategoryId));
    }

    [Theory]
    [InlineData("/api/v1/categories")]
    [InlineData("/api/v2/categories?page=1&pageSize=5")]
    [InlineData("/api/v1/products")]
    public async Task Lists_TellTheClientToCacheThemForAMinute(string path)
    {
        var response = await Client.GetAsync(Url(path));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(TimeSpan.FromMinutes(1), response.Headers.CacheControl?.MaxAge);
        Assert.True(response.Headers.CacheControl?.Private);
    }

    [Fact]
    public async Task SingleProduct_IsNotCached()
    {
        var productId = await CreateProductAsync(await CreateCategoryAsync());

        var response = await Client.GetAsync(Url($"/api/v1/products/{productId}"));

        Assert.Null(response.Headers.CacheControl?.MaxAge);
    }
}
