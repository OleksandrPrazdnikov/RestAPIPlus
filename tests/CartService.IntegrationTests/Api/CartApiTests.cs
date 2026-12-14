using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace CartService.IntegrationTests.Api;

/// <summary>Drives the HTTP API end to end: routing, versioning, serialization, error mapping and the store.</summary>
public sealed class CartApiTests : IDisposable
{
    private readonly CartApiFactory _factory = new();
    private readonly HttpClient _client;

    public CartApiTests() => _client = _factory.CreateClient();

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private static Uri Url(string path) => new(path, UriKind.Relative);

    private Task<HttpResponseMessage> AddAsync(string key, object item, int version = 1) =>
        _client.PostAsJsonAsync(Url($"/api/v{version}/carts/{key}/items"), item);

    private static object Mug(int quantity = 1) => new { id = 1, name = "Mug", price = 9.5m, quantity };

    [Fact]
    public async Task AddItem_ToUnknownCart_CreatesItAndReturns200()
    {
        var response = await AddAsync("alice", new { id = 7, name = "Phone", price = 499.99m, quantity = 2, image = "https://cdn.example.com/p.png" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var line = (await response.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal(7, (int)line["id"]!);
        Assert.Equal(2, (int)line["quantity"]!);

        var cart = (await _client.GetFromJsonAsync<JsonObject>(Url("/api/v1/carts/alice")))!;
        Assert.Equal("alice", (string)cart["key"]!);
        Assert.Equal(499.99m, (decimal)cart["items"]![0]!["price"]!);
    }

    [Fact]
    public async Task AddItem_SameItemTwice_SumsTheQuantity()
    {
        await AddAsync("alice", Mug(2));

        var response = await AddAsync("alice", Mug(3));

        Assert.Equal(5, (int)(await response.Content.ReadFromJsonAsync<JsonObject>())!["quantity"]!);
        var cart = (await _client.GetFromJsonAsync<JsonObject>(Url("/api/v1/carts/alice")))!;
        Assert.Single(cart["items"]!.AsArray());
    }

    [Fact]
    public async Task AddItem_ToDifferentKeys_KeepsTheCartsApart()
    {
        await AddAsync("alice", Mug());
        await AddAsync("bob", new { id = 2, name = "Cup", price = 1m, quantity = 1 });

        var alice = (await _client.GetFromJsonAsync<JsonObject>(Url("/api/v1/carts/alice")))!;
        var bob = (await _client.GetFromJsonAsync<JsonObject>(Url("/api/v1/carts/bob")))!;

        Assert.Equal(1, (int)alice["items"]![0]!["id"]!);
        Assert.Equal(2, (int)bob["items"]![0]!["id"]!);
    }

    [Fact]
    public async Task AddItem_SameItemAgainWithoutImage_KeepsTheImage()
    {
        await AddAsync("alice", new { id = 1, name = "Mug", price = 9.5m, quantity = 1, image = "https://cdn.example.com/mug.png" });

        var response = await AddAsync("alice", Mug());

        var line = (await response.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal("https://cdn.example.com/mug.png", (string)line["image"]!);
        Assert.Equal(2, (int)line["quantity"]!);
    }

    [Fact]
    public async Task AddItem_ManyRequestsAtOnce_AreAllCounted()
    {
        var responses = await Task.WhenAll(Enumerable.Range(1, 60).Select(_ => AddAsync("alice", Mug(2))));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        var items = (await _client.GetFromJsonAsync<JsonArray>(Url("/api/v2/carts/alice")))!;
        Assert.Equal(120, (int)Assert.Single(items)!["quantity"]!);
    }

    [Fact]
    public async Task AddAndDelete_AtOnce_LeaveAConsistentCart()
    {
        await Task.WhenAll(Enumerable.Range(1, 30).Select(i => AddAsync("alice", new { id = i, name = "Item", price = 1m, quantity = 1 })));

        await Task.WhenAll(
            Enumerable.Range(1, 30).Where(i => i % 2 == 0).Select(i => _client.DeleteAsync(Url($"/api/v1/carts/alice/items/{i}")))
                .Concat(Enumerable.Range(31, 10).Select(async i => (await AddAsync("alice", new { id = i, name = "Item", price = 1m, quantity = 1 }))
                    .EnsureSuccessStatusCode())));

        var ids = (await _client.GetFromJsonAsync<JsonArray>(Url("/api/v2/carts/alice")))!.Select(i => (int)i!["id"]!).Order().ToList();
        Assert.Equal(Enumerable.Range(1, 30).Where(i => i % 2 == 1).Concat(Enumerable.Range(31, 10)), ids);
    }

    [Theory]
    [InlineData("{\"id\":0,\"name\":\"Mug\",\"price\":1,\"quantity\":1}")]
    [InlineData("{\"id\":1,\"name\":\"\",\"price\":1,\"quantity\":1}")]
    [InlineData("{\"id\":1,\"name\":\"Mug\",\"price\":-1,\"quantity\":1}")]
    [InlineData("{\"id\":1,\"name\":\"Mug\",\"price\":1.234,\"quantity\":1}")]
    [InlineData("{\"id\":1,\"name\":\"Mug\",\"price\":1,\"quantity\":0}")]
    [InlineData("{\"id\":1,\"name\":\"Mug\",\"price\":1,\"quantity\":1,\"image\":\"ftp://example.com/a.png\"}")]
    [InlineData("{\"id\":1,\"price\":1,\"quantity\":1}")]
    [InlineData("{\"id\":1,\"name\":\"Mug\",\"quantity\":1}")]
    [InlineData("not json")]
    public async Task AddItem_InvalidBody_Returns400AndCreatesNoCart(string body)
    {
        using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");

        var response = await _client.PostAsync(Url("/api/v1/carts/alice/items"), content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync(Url("/api/v1/carts/alice"))).StatusCode);
    }

    [Fact]
    public async Task AddItem_TooLongKey_Returns400()
    {
        var response = await AddAsync(new string('k', 101), Mug());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetCart_Unknown_Returns404ProblemDetails()
    {
        var response = await _client.GetAsync(Url("/api/v1/carts/nobody"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task GetCart_V1ReturnsTheCartModel_V2ReturnsTheListOfItems()
    {
        await AddAsync("alice", Mug(2));

        var v1 = (await _client.GetFromJsonAsync<JsonNode>(Url("/api/v1/carts/alice")))!;
        var v2 = (await _client.GetFromJsonAsync<JsonNode>(Url("/api/v2/carts/alice")))!;

        Assert.IsType<JsonObject>(v1);
        Assert.Equal("alice", (string)v1["key"]!);
        Assert.Equal(1, (int)v1["items"]![0]!["id"]!);
        var items = Assert.IsType<JsonArray>(v2);
        Assert.Equal(1, (int)items[0]!["id"]!);
        Assert.Equal(2, (int)items[0]!["quantity"]!);
    }

    [Fact]
    public async Task AddItem_IsAvailableInBothVersionsAndSharesTheStore()
    {
        await AddAsync("alice", Mug(), version: 1);
        await AddAsync("alice", new { id = 2, name = "Cup", price = 1m, quantity = 1 }, version: 2);

        var items = (await _client.GetFromJsonAsync<JsonArray>(Url("/api/v2/carts/alice")))!;

        Assert.Equal([1, 2], items.Select(i => (int)i!["id"]!).Order());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task DeleteItem_Returns200AndRemovesOnlyThatItem(int version)
    {
        await AddAsync("alice", Mug());
        await AddAsync("alice", new { id = 2, name = "Cup", price = 1m, quantity = 1 });

        var response = await _client.DeleteAsync(Url($"/api/v{version}/carts/alice/items/1"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = (await _client.GetFromJsonAsync<JsonArray>(Url("/api/v2/carts/alice")))!;
        Assert.Equal(2, (int)Assert.Single(items)!["id"]!);
    }

    [Fact]
    public async Task DeleteItem_UnknownCartOrItem_Returns404()
    {
        await AddAsync("alice", Mug());

        var noCart = await _client.DeleteAsync(Url("/api/v1/carts/nobody/items/1"));
        var noItem = await _client.DeleteAsync(Url("/api/v1/carts/alice/items/99"));
        var again = await _client.DeleteAsync(Url("/api/v1/carts/alice/items/1"));
        var removedTwice = await _client.DeleteAsync(Url("/api/v1/carts/alice/items/1"));

        Assert.Equal(HttpStatusCode.NotFound, noCart.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, noItem.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, removedTwice.StatusCode);
    }

    [Fact]
    public async Task DeleteItem_LastItem_LeavesAnEmptyCart()
    {
        await AddAsync("alice", Mug());
        await _client.DeleteAsync(Url("/api/v1/carts/alice/items/1"));

        var v1 = (await _client.GetFromJsonAsync<JsonObject>(Url("/api/v1/carts/alice")))!;
        var v2 = (await _client.GetFromJsonAsync<JsonArray>(Url("/api/v2/carts/alice")))!;

        Assert.Empty(v1["items"]!.AsArray());
        Assert.Empty(v2);
    }

    [Fact]
    public async Task DeleteItem_NonNumericItemId_IsNotFoundByRouting()
    {
        var response = await _client.DeleteAsync(Url("/api/v1/carts/alice/items/abc"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task UnsupportedApiVersion_IsNotFound()
    {
        var response = await _client.GetAsync(Url("/api/v9/carts/alice"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("v1", "1.0")]
    [InlineData("v2", "2.0")]
    public async Task EachApiVersionHasItsOwnSelfDocumentingOpenApiDocument(string document, string version)
    {
        var json = (await _client.GetFromJsonAsync<JsonObject>(Url($"/openapi/{document}.json")))!;

        Assert.Equal(version, (string)json["info"]!["version"]!);
        Assert.Equal("Cart Service API", (string)json["info"]!["title"]!);
        var paths = json["paths"]!.AsObject();
        Assert.All(paths.Select(p => p.Key), p => Assert.StartsWith($"/api/{document}/carts", p, StringComparison.Ordinal));

        // The text comes from the XML documentation comments of the controller.
        var add = paths[$"/api/{document}/carts/{{key}}/items"]!["post"]!;
        Assert.Equal("Adds an item to a cart.", (string)add["summary"]!);
        Assert.Contains("200", add["responses"]!.AsObject().Select(r => r.Key));
        Assert.Contains("400", add["responses"]!.AsObject().Select(r => r.Key));
        var remove = paths[$"/api/{document}/carts/{{key}}/items/{{itemId}}"]!["delete"]!;
        Assert.Equal("Removes an item from a cart.", (string)remove["summary"]!);
    }

    [Fact]
    public async Task OpenApiDocument_StatesLimitsAndErrorMediaTypes()
    {
        var json = (await _client.GetFromJsonAsync<JsonObject>(Url("/openapi/v1.json")))!;

        var schema = json["components"]!["schemas"]!["AddCartItemRequest"]!["properties"]!;
        Assert.Equal(50, (int)schema["name"]!["maxLength"]!);
        Assert.Equal(1, (int)schema["quantity"]!["minimum"]!);
        var responses = json["paths"]!["/api/v1/carts/{key}"]!["get"]!["responses"]!.AsObject();
        Assert.Equal(["application/problem+json"], responses["404"]!["content"]!.AsObject().Select(c => c.Key));
        Assert.Equal(["application/json"], responses["200"]!["content"]!.AsObject().Select(c => c.Key));
    }

    [Fact]
    public async Task OpenApiDocuments_DescribeTheDifferenceBetweenVersions()
    {
        var v1 = (await _client.GetFromJsonAsync<JsonObject>(Url("/openapi/v1.json")))!;
        var v2 = (await _client.GetFromJsonAsync<JsonObject>(Url("/openapi/v2.json")))!;

        var v1Schema = (string)v1["paths"]!["/api/v1/carts/{key}"]!["get"]!["responses"]!["200"]!["content"]!["application/json"]!["schema"]!["$ref"]!;
        var v2Schema = v2["paths"]!["/api/v2/carts/{key}"]!["get"]!["responses"]!["200"]!["content"]!["application/json"]!["schema"]!;

        Assert.EndsWith("/CartResponse", v1Schema, StringComparison.Ordinal);
        Assert.Equal("array", (string)v2Schema["type"]!);
    }
}
