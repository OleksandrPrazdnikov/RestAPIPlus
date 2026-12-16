using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using RestAPIPlus.Tests;

namespace CartService.IntegrationTests.Api;

/// <summary>The cart with a Catalog Service configured: the catalog decides what an item is and costs.</summary>
public sealed class CartApiCatalogTests : IDisposable
{
    private readonly TempDatabase _database = new();
    private readonly StubCatalogHandler _catalog = new();
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;

    public CartApiCatalogTests()
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Cart", _database.ConnectionString);
            builder.UseSetting("Messaging:Transport", "InProcess");
            builder.UseSetting("Catalog:BaseUrl", "http://catalog.test/");
            builder.UseTestJwt();
            builder.ConfigureServices(services =>
                services.ConfigureAll<HttpClientFactoryOptions>(options =>
                    options.HttpMessageHandlerBuilderActions.Add(b => b.PrimaryHandler = _catalog)));
        });
        _client = _factory.CreateClient().WithToken(_token);
    }

    private readonly string _token = TestJwt.CreateToken("customer", TestJwt.StoreCustomer);

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
        _catalog.Dispose();
        _database.Dispose();
    }

    private static Uri Url(string path) => new(path, UriKind.Relative);

    [Fact]
    public async Task AddItem_UsesTheCatalogPriceAndNameInsteadOfTheClientValues()
    {
        var response = await _client.PostAsJsonAsync(Url("/api/v1/carts/alice/items"), new { id = 7, name = "Cheap", price = 0.01m, quantity = 2 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var line = (await response.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal("Phone", (string)line["name"]!);
        Assert.Equal(499.99m, (decimal)line["price"]!);
        Assert.Equal("https://cdn.example.com/phone.png", (string)line["image"]!);
        Assert.Equal(2, (int)line["quantity"]!);

        var items = (await _client.GetFromJsonAsync<JsonArray>(Url("/api/v2/carts/alice")))!;
        Assert.Equal(499.99m, (decimal)Assert.Single(items)!["price"]!);
    }

    [Fact]
    public async Task AddItem_ProductUnknownToTheCatalog_Returns400AndCreatesNoCart()
    {
        var response = await _client.PostAsJsonAsync(Url("/api/v1/carts/alice/items"), new { id = 404, name = "Ghost", price = 1m, quantity = 1 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync(Url("/api/v1/carts/alice"))).StatusCode);
    }

    [Fact]
    public async Task AddItem_CatalogDown_Returns503ProblemDetails()
    {
        var response = await _client.PostAsJsonAsync(Url("/api/v1/carts/alice/items"), new { id = 500, name = "Phone", price = 1m, quantity = 1 });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync(Url("/api/v1/carts/alice"))).StatusCode);
    }

    [Fact]
    public async Task AddItem_MalformedRequest_IsRejectedWithoutAskingTheCatalog()
    {
        var response = await _client.PostAsJsonAsync(Url("/api/v1/carts/alice/items"), new { id = 7, name = "Phone", price = 1m, quantity = 0 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(_catalog.Requested);
    }

    [Fact]
    public async Task AddItem_AskedTheCatalogForTheRightProduct()
    {
        await _client.PostAsJsonAsync(Url("/api/v1/carts/alice/items"), new { id = 7, name = "Phone", price = 1m, quantity = 1 });

        Assert.Equal(["http://catalog.test/api/v1/products/7"], _catalog.Requested);
    }

    [Fact]
    public async Task AddItem_PassesTheCallersAccessTokenOnToTheCatalog()
    {
        await _client.PostAsJsonAsync(Url("/api/v1/carts/alice/items"), new { id = 7, name = "Phone", price = 1m, quantity = 1 });

        Assert.Equal([$"Bearer {_token}"], _catalog.Authorizations);
    }

    private sealed class StubCatalogHandler : HttpMessageHandler
    {
        private readonly List<string> _requested = [];
        private readonly List<string> _authorizations = [];

        public IReadOnlyList<string> Requested => _requested;

        public IReadOnlyList<string> Authorizations => _authorizations;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            _requested.Add(request.RequestUri!.ToString());
            _authorizations.Add(request.Headers.Authorization?.ToString() ?? "");
            return Task.FromResult(request.RequestUri.AbsolutePath switch
            {
                "/api/v1/products/7" => Json("""{"id":7,"name":"Phone","description":"<p>x</p>","image":"https://cdn.example.com/phone.png","categoryId":1,"price":499.99,"amount":10}"""),
                "/api/v1/products/500" => new HttpResponseMessage(HttpStatusCode.InternalServerError),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            });
        }

        private static HttpResponseMessage Json(string body) =>
            new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}
