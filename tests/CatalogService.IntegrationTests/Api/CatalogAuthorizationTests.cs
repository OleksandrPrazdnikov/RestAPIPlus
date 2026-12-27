using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using RestAPIPlus.Tests;

namespace CatalogService.IntegrationTests.Api;

/// <summary>Who may do what in the catalog: reading needs any valid token, changing needs the admin role.</summary>
public sealed class CatalogAuthorizationTests : IClassFixture<CatalogDatabaseFixture>, IDisposable
{
    private readonly CatalogApiFactory _factory;
    private readonly HttpClient _admin;
    private readonly HttpClient _manager;
    private readonly HttpClient _customer;
    private readonly HttpClient _anonymous;

    public CatalogAuthorizationTests(CatalogDatabaseFixture database)
    {
        _factory = new CatalogApiFactory(database.ConnectionString);
        _admin = _factory.CreateClient();
        _manager = _factory.CreateClient().WithRoles(TestJwt.Manager);
        _customer = _factory.CreateClient().WithRoles(TestJwt.StoreCustomer);
        _anonymous = _factory.CreateClient().WithToken(null);
    }

    public void Dispose()
    {
        _admin.Dispose();
        _manager.Dispose();
        _customer.Dispose();
        _anonymous.Dispose();
        _factory.Dispose();
    }

    private static Uri Url(string path) => new(path, UriKind.Relative);

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..20];

    private async Task<(int CategoryId, int ProductId)> CreateCategoryWithProductAsync()
    {
        var category = await _admin.PostAsJsonAsync(Url("/api/v1/categories"), new { name = Unique("cat") });
        var categoryId = (int)(await category.Content.ReadFromJsonAsync<JsonObject>())!["id"]!;
        var product = await _admin.PostAsJsonAsync(Url("/api/v1/products"), new { name = Unique("prod"), categoryId, price = 5m, amount = 1 });
        return (categoryId, (int)(await product.Content.ReadFromJsonAsync<JsonObject>())!["id"]!);
    }

    private static async Task<HttpResponseMessage[]> SendEveryChangeAsync(HttpClient client, int categoryId, int productId) =>
    [
        await client.PostAsJsonAsync(Url("/api/v1/categories"), new { name = Unique("cat") }),
        await client.PutAsJsonAsync(Url($"/api/v1/categories/{categoryId}"), new { name = "hacked" }),
        await client.DeleteAsync(Url($"/api/v1/categories/{categoryId}")),
        await client.PostAsJsonAsync(Url("/api/v1/products"), new { name = Unique("prod"), categoryId, price = 1m, amount = 1 }),
        await client.PutAsJsonAsync(Url($"/api/v1/products/{productId}"), new { name = "hacked", categoryId, price = 0.01m, amount = 1 }),
        await client.DeleteAsync(Url($"/api/v1/products/{productId}")),
    ];

    [Theory]
    [InlineData("/api/v1")]
    [InlineData("/api/v1/categories")]
    [InlineData("/api/v2/categories")]
    [InlineData("/api/v1/products")]
    [InlineData("/api/v1/products/1/properties")]
    public async Task Read_WithoutToken_Returns401(string path)
    {
        var response = await _anonymous.GetAsync(Url(path));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("Bearer", response.Headers.WwwAuthenticate.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Read_IsOpenToEveryRole()
    {
        var (categoryId, productId) = await CreateCategoryWithProductAsync();

        foreach (var client in new[] { _customer, _manager, _admin })
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Url("/api/v1/categories"))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Url($"/api/v1/categories/{categoryId}"))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Url($"/api/v1/products?categoryId={categoryId}"))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Url($"/api/v1/products/{productId}"))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Url($"/api/v1/products/{productId}/properties"))).StatusCode);
        }
    }

    [Fact]
    public async Task Changes_WithoutToken_Return401()
    {
        var (categoryId, productId) = await CreateCategoryWithProductAsync();

        var responses = await SendEveryChangeAsync(_anonymous, categoryId, productId);

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode));
    }

    [Theory]
    [InlineData(TestJwt.StoreCustomer)]
    [InlineData(TestJwt.Manager)]
    public async Task Changes_WithoutAdminRole_Return403AndChangeNothing(string role)
    {
        var (categoryId, productId) = await CreateCategoryWithProductAsync();
        using var client = _factory.CreateClient().WithRoles(role);

        var responses = await SendEveryChangeAsync(client, categoryId, productId);

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode));
        var product = (await _admin.GetFromJsonAsync<JsonObject>(Url($"/api/v1/products/{productId}")))!;
        Assert.Equal(5m, (decimal)product["price"]!);
    }

    [Fact]
    public async Task Changes_ByAdmin_AreAllowed()
    {
        var (categoryId, productId) = await CreateCategoryWithProductAsync();
        using var admin = _factory.CreateClient().WithRoles(TestJwt.Admin);

        Assert.Equal(HttpStatusCode.OK,
            (await admin.PutAsJsonAsync(Url($"/api/v1/products/{productId}"), new { name = Unique("prod"), categoryId, price = 6m, amount = 2 })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync(Url($"/api/v1/products/{productId}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync(Url($"/api/v1/categories/{categoryId}"))).StatusCode);
    }

    [Fact]
    public async Task ForgedToken_Returns401()
    {
        using var client = _factory.CreateClient().WithToken(TestJwt.CreateForgedToken(TestJwt.Admin));

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync(Url("/api/v1/categories"), new { name = Unique("cat") })).StatusCode);
    }

    [Fact]
    public async Task TokenForAnotherApi_Returns401()
    {
        using var client = _factory.CreateClient().WithToken(TestJwt.CreateTokenForAudience("orders-api", TestJwt.Admin));

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Url("/api/v1/categories"))).StatusCode);
    }

    [Theory]
    [InlineData("/openapi/v1.json")]
    [InlineData("/scalar")]
    [InlineData("/health")]
    public async Task DocumentationAndHealth_AreOpenWithoutToken(string path) =>
        Assert.Equal(HttpStatusCode.OK, (await _anonymous.GetAsync(Url(path))).StatusCode);
}
