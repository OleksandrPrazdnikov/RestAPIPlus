using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace CatalogService.IntegrationTests.Api;

/// <summary>Drives the HTTP API end to end: routing, versioning, serialization, error mapping and the database.</summary>
public sealed class CatalogApiTests : IClassFixture<CatalogDatabaseFixture>, IDisposable
{
    private readonly CatalogApiFactory _factory;
    private readonly HttpClient _client;

    public CatalogApiTests(CatalogDatabaseFixture database)
    {
        _factory = new CatalogApiFactory(database.ConnectionString);
        _client = _factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..20];

    private async Task<JsonObject> PostAsync(string url, object body, HttpStatusCode expected = HttpStatusCode.Created)
    {
        var response = await _client.PostAsJsonAsync(new Uri(url, UriKind.Relative), body);
        Assert.True(expected == response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonObject>())!;
    }

    private async Task<int> CreateCategoryAsync(int? parentId = null, string? name = null) =>
        (int)(await PostAsync("/api/v1/categories", new { name = name ?? Unique("cat"), parentId }))["id"]!;

    private async Task<int> CreateProductAsync(int categoryId, string? name = null) =>
        (int)(await PostAsync("/api/v1/products", new { name = name ?? Unique("prod"), categoryId, price = 9.5m, amount = 3 }))["id"]!;

    [Fact]
    public async Task Root_ListsTheEntryPointsOfTheVersion()
    {
        var root = (await _client.GetFromJsonAsync<JsonObject>(new Uri("/api/v1", UriKind.Relative)))!;

        var hrefs = root["links"]!.AsArray().ToDictionary(l => (string)l!["rel"]!, l => (string)l!["href"]!);
        Assert.Equal("/api/v1/categories", hrefs["categories"]);
        Assert.Equal("/api/v1/products", hrefs["products"]);
        Assert.Equal("/openapi/v1.json", hrefs["describedby"]);
    }

    [Fact]
    public async Task PostCategory_Returns201WithLocationAndBody()
    {
        var response = await _client.PostAsJsonAsync(new Uri("/api/v1/categories", UriKind.Relative), new { name = "Books" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal("Books", (string)body["name"]!);
        Assert.EndsWith($"/api/v1/categories/{(int)body["id"]!}", response.Headers.Location!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetCategory_CarriesLinksToWhatCanBeDoneNext()
    {
        var parentId = await CreateCategoryAsync();
        var childId = await CreateCategoryAsync(parentId);

        var child = (await _client.GetFromJsonAsync<JsonObject>(new Uri($"/api/v1/categories/{childId}", UriKind.Relative)))!;

        var links = child["links"]!.AsArray().ToDictionary(l => (string)l!["rel"]!, l => ((string)l!["href"]!, (string)l["method"]!));
        Assert.Equal(($"/api/v1/categories/{childId}", "PUT"), links["update"]);
        Assert.Equal(($"/api/v1/categories/{childId}", "DELETE"), links["delete"]);
        Assert.Equal(($"/api/v1/categories/{parentId}", "GET"), links["parent"]);
        Assert.Equal(($"/api/v1/products?categoryId={childId}", "GET"), links["products"]);
    }

    [Fact]
    public async Task PostCategory_ResponseIsPlainLevelTwo_WithoutLinks()
    {
        var created = await PostAsync("/api/v1/categories", new { name = Unique("plain") });

        Assert.False(created.ContainsKey("links"));
    }

    [Fact]
    public async Task GetUnknownCategory_Returns404ProblemDetails()
    {
        var response = await _client.GetAsync(new Uri($"/api/v1/categories/{int.MaxValue}", UriKind.Relative));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task PostCategory_WithInvalidName_Returns400()
    {
        var problem = await PostAsync("/api/v1/categories", new { name = new string('x', 51) }, HttpStatusCode.BadRequest);

        Assert.Equal(400, (int)problem["status"]!);
    }

    [Fact]
    public async Task PostCategory_WithUnknownParent_Returns400()
    {
        var problem = await PostAsync("/api/v1/categories", new { name = Unique("orphan"), parentId = int.MaxValue }, HttpStatusCode.BadRequest);

        Assert.Contains("does not exist", (string)problem["detail"]!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PutCategory_ReplacesTheData_AndUnknownIdReturns404()
    {
        var id = await CreateCategoryAsync();

        var response = await _client.PutAsJsonAsync(new Uri($"/api/v1/categories/{id}", UriKind.Relative), new { name = "Renamed" });
        var missing = await _client.PutAsJsonAsync(new Uri($"/api/v1/categories/{int.MaxValue}", UriKind.Relative), new { name = "Renamed" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Renamed", (string)(await response.Content.ReadFromJsonAsync<JsonObject>())!["name"]!);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task PutCategory_UnderItsOwnDescendant_Returns409()
    {
        var parentId = await CreateCategoryAsync();
        var childId = await CreateCategoryAsync(parentId);

        var response = await _client.PutAsJsonAsync(new Uri($"/api/v1/categories/{parentId}", UriKind.Relative), new { name = "Loop", parentId = childId });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task DeleteCategory_RemovesItsProductsToo_AndSecondDeleteReturns404()
    {
        var categoryId = await CreateCategoryAsync();
        var productId = await CreateProductAsync(categoryId);

        var deleted = await _client.DeleteAsync(new Uri($"/api/v1/categories/{categoryId}", UriKind.Relative));
        var product = await _client.GetAsync(new Uri($"/api/v1/products/{productId}", UriKind.Relative));
        var deletedAgain = await _client.DeleteAsync(new Uri($"/api/v1/categories/{categoryId}", UriKind.Relative));

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, product.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, deletedAgain.StatusCode);
    }

    [Fact]
    public async Task DeleteCategory_WithSubcategories_Returns409AndKeepsTheProducts()
    {
        var parentId = await CreateCategoryAsync();
        await CreateCategoryAsync(parentId);
        var productId = await CreateProductAsync(parentId);

        var response = await _client.DeleteAsync(new Uri($"/api/v1/categories/{parentId}", UriKind.Relative));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync(new Uri($"/api/v1/products/{productId}", UriKind.Relative))).StatusCode);
    }

    [Fact]
    public async Task ListCategories_V1ReturnsAPlainArray_V2ReturnsAPageWithLinks()
    {
        var id = await CreateCategoryAsync();

        var v1 = (await _client.GetFromJsonAsync<JsonArray>(new Uri("/api/v1/categories", UriKind.Relative)))!;
        var v2 = (await _client.GetFromJsonAsync<JsonObject>(new Uri("/api/v2/categories?page=1&pageSize=1", UriKind.Relative)))!;

        Assert.Contains(v1, c => (int)c!["id"]! == id);
        Assert.Single(v2["items"]!.AsArray());
        Assert.Equal(1, (int)v2["pageSize"]!);
        Assert.True((int)v2["totalCount"]! >= 1);
        Assert.Contains(v2["links"]!.AsArray(), l => (string)l!["rel"]! == "self");
    }

    [Fact]
    public async Task PostProduct_Returns201_AndGetProductCarriesLinks()
    {
        var categoryId = await CreateCategoryAsync();
        var created = await PostAsync("/api/v1/products", new
        {
            name = "Phone",
            description = "<p>Smart</p>",
            image = "https://cdn.example.com/phone.png",
            categoryId,
            price = 499.99m,
            amount = 10,
        });

        var product = (await _client.GetFromJsonAsync<JsonObject>(new Uri($"/api/v1/products/{(int)created["id"]!}", UriKind.Relative)))!;

        Assert.Equal("<p>Smart</p>", (string)product["description"]!);
        Assert.Equal(499.99m, (decimal)product["price"]!);
        var rels = product["links"]!.AsArray().Select(l => (string)l!["rel"]!).ToList();
        Assert.Equal(["self", "update", "delete", "properties", "category", "products"], rels);
    }

    [Fact]
    public async Task PostProduct_Invalid_Returns400()
    {
        var categoryId = await CreateCategoryAsync();

        await PostAsync("/api/v1/products", new { name = "Free", categoryId, price = -1m, amount = 1 }, HttpStatusCode.BadRequest);
        await PostAsync("/api/v1/products", new { name = "None", categoryId, price = 1m, amount = 0 }, HttpStatusCode.BadRequest);
        // Value-type fields must be sent: a missing price is not read as 0.
        await PostAsync("/api/v1/products", new { name = "NoPrice", categoryId, amount = 1 }, HttpStatusCode.BadRequest);
        await PostAsync("/api/v1/products", new { name = "Ghost", categoryId = int.MaxValue, price = 1m, amount = 1 }, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task PutProduct_ReplacesTheData_AndDeleteRemovesIt()
    {
        var categoryId = await CreateCategoryAsync();
        var id = await CreateProductAsync(categoryId);

        var updated = await _client.PutAsJsonAsync(
            new Uri($"/api/v1/products/{id}", UriKind.Relative), new { name = "Renamed", categoryId, price = 1m, amount = 2 });
        var deleted = await _client.DeleteAsync(new Uri($"/api/v1/products/{id}", UriKind.Relative));
        var gone = await _client.GetAsync(new Uri($"/api/v1/products/{id}", UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal("Renamed", (string)(await updated.Content.ReadFromJsonAsync<JsonObject>())!["name"]!);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [Fact]
    public async Task ListProducts_FiltersByCategoryAndPaginatesWithNavigationLinks()
    {
        var categoryId = await CreateCategoryAsync();
        var otherCategoryId = await CreateCategoryAsync();
        await CreateProductAsync(otherCategoryId);
        var ids = new List<int>();
        foreach (var name in new[] { "a", "b", "c" })
        {
            ids.Add(await CreateProductAsync(categoryId, name));
        }

        var first = (await _client.GetFromJsonAsync<JsonObject>(new Uri($"/api/v1/products?categoryId={categoryId}&page=1&pageSize=2", UriKind.Relative)))!;
        var second = (await _client.GetFromJsonAsync<JsonObject>(new Uri($"/api/v1/products?categoryId={categoryId}&page=2&pageSize=2", UriKind.Relative)))!;

        Assert.Equal(ids.Take(2), first["items"]!.AsArray().Select(p => (int)p!["id"]!));
        Assert.Equal(ids.Skip(2), second["items"]!.AsArray().Select(p => (int)p!["id"]!));
        Assert.Equal(3, (int)first["totalCount"]!);
        Assert.Equal(2, (int)first["totalPages"]!);

        var firstLinks = first["links"]!.AsArray().ToDictionary(l => (string)l!["rel"]!, l => (string)l!["href"]!);
        Assert.Equal($"/api/v1/products?categoryId={categoryId}&page=2&pageSize=2", firstLinks["next"]);
        Assert.False(firstLinks.ContainsKey("prev"));
        var secondRels = second["links"]!.AsArray().Select(l => (string)l!["rel"]!).ToList();
        Assert.Contains("prev", secondRels);
        Assert.DoesNotContain("next", secondRels);
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("pageSize=0")]
    [InlineData("pageSize=101")]
    [InlineData("page=abc")]
    public async Task ListProducts_WithInvalidPaging_Returns400(string query)
    {
        var response = await _client.GetAsync(new Uri($"/api/v1/products?{query}", UriKind.Relative));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task UnsupportedApiVersion_IsNotFound()
    {
        var response = await _client.GetAsync(new Uri("/api/v9/products", UriKind.Relative));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("v1", "1.0")]
    [InlineData("v2", "2.0")]
    public async Task EachApiVersionHasItsOwnOpenApiDocument(string document, string version)
    {
        var json = (await _client.GetFromJsonAsync<JsonObject>(new Uri($"/openapi/{document}.json", UriKind.Relative)))!;

        Assert.Equal(version, (string)json["info"]!["version"]!);
        var paths = json["paths"]!.AsObject().Select(p => p.Key).ToList();
        Assert.All(paths, p => Assert.StartsWith($"/api/{document}", p, StringComparison.Ordinal));
        Assert.Contains($"/api/{document}/products/{{id}}", paths);
        Assert.Contains($"/api/{document}/categories", paths);
    }

    [Fact]
    public async Task OpenApiDocuments_DescribeTheDifferenceBetweenVersions()
    {
        var v1 = (await _client.GetFromJsonAsync<JsonObject>(new Uri("/openapi/v1.json", UriKind.Relative)))!;
        var v2 = (await _client.GetFromJsonAsync<JsonObject>(new Uri("/openapi/v2.json", UriKind.Relative)))!;

        var v1Parameters = v1["paths"]!["/api/v1/categories"]!["get"]!["parameters"];
        var v2Parameters = v2["paths"]!["/api/v2/categories"]!["get"]!["parameters"]!.AsArray();
        Assert.True(v1Parameters is null || v1Parameters.AsArray().Count == 0);
        Assert.Equal(["page", "pageSize"], v2Parameters.Select(p => (string)p!["name"]!).Order());
    }

    [Fact]
    public async Task OpenApiDocument_StatesLimitsDescriptionsAndErrorMediaTypes()
    {
        var json = (await _client.GetFromJsonAsync<JsonObject>(new Uri("/openapi/v1.json", UriKind.Relative)))!;

        var schema = json["components"]!["schemas"]!["SaveProductRequest"]!["properties"]!;
        Assert.Equal(50, (int)schema["name"]!["maxLength"]!);
        Assert.Equal(1, (int)schema["amount"]!["minimum"]!);
        Assert.Equal("Name, at most 50 characters.", (string)schema["name"]!["description"]!);
        Assert.Equal("Catalog Service API", (string)json["info"]!["title"]!);

        var put = json["paths"]!["/api/v1/products/{id}"]!["put"]!;
        Assert.Equal("Replaces the data of a product.", (string)put["summary"]!);
        var responses = put["responses"]!.AsObject();
        Assert.Contains("412", responses.Select(r => r.Key));
        Assert.Equal(["application/problem+json"], responses["412"]!["content"]!.AsObject().Select(c => c.Key));
        Assert.Equal(["application/json"], responses["200"]!["content"]!.AsObject().Select(c => c.Key));
    }

    [Fact]
    public async Task OpenApiDocument_ListsEveryRequiredOperation()
    {
        var json = (await _client.GetFromJsonAsync<JsonObject>(new Uri("/openapi/v1.json", UriKind.Relative)))!;

        var operations = json["paths"]!.AsObject()
            .SelectMany(p => p.Value!.AsObject().Select(o => $"{o.Key.ToUpperInvariant()} {p.Key}"))
            .ToHashSet();

        Assert.Superset(
            new HashSet<string>
            {
                "GET /api/v1/categories", "POST /api/v1/categories", "PUT /api/v1/categories/{id}", "DELETE /api/v1/categories/{id}",
                "GET /api/v1/products", "POST /api/v1/products", "PUT /api/v1/products/{id}", "DELETE /api/v1/products/{id}",
            },
            operations);
    }
}
