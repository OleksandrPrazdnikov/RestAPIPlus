using System.Net.Http.Json;
using System.Text.Json.Nodes;
using CatalogService.Api.GraphQL;
using CatalogService.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CatalogService.IntegrationTests.GraphQL;

/// <summary>The GraphQL API end to end: queries, paging, filtering, the category subgraph, mutations and errors.</summary>
public sealed class CatalogGraphQLTests : IClassFixture<CatalogDatabaseFixture>, IDisposable
{
    private const string AddCategory = """
        mutation($name: String!, $parentId: Int) {
          addCategory(input: { name: $name, parentId: $parentId }) { id name parentId version }
        }
        """;

    private const string AddProduct = """
        mutation($name: String!, $categoryId: Int!, $price: Decimal!) {
          addProduct(input: { name: $name, categoryId: $categoryId, price: $price, amount: 3 }) {
            id name price amount version category { id name }
          }
        }
        """;

    private const string ProductsOfCategory = """
        query($categoryId: Int, $skip: Int, $take: Int) {
          products(categoryId: $categoryId, skip: $skip, take: $take) {
            totalCount
            pageInfo { hasNextPage hasPreviousPage }
            items { id name categoryId category { id name } }
          }
        }
        """;

    private readonly CatalogGraphQLFactory _factory;
    private readonly HttpClient _client;

    public CatalogGraphQLTests(CatalogDatabaseFixture database)
    {
        _factory = new CatalogGraphQLFactory(database.ConnectionString);
        _client = _factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..20];

    private async Task<int> CreateCategoryAsync(string? name = null, int? parentId = null) =>
        (int)(await _client.DataAsync(AddCategory, new { name = name ?? Unique("cat"), parentId }))["addCategory"]!["id"]!;

    private async Task<int> CreateProductAsync(int categoryId, string? name = null, decimal price = 9.5m) =>
        (int)(await _client.DataAsync(AddProduct, new { name = name ?? Unique("prod"), categoryId, price }))["addProduct"]!["id"]!;

    [Fact]
    public async Task Categories_AreListedByName_WithTheirFields()
    {
        var parentId = await CreateCategoryAsync("aaa-" + Unique("parent"));
        var childId = await CreateCategoryAsync("aab-" + Unique("child"), parentId);

        var data = await _client.DataAsync("{ categories(take: 100) { totalCount items { id name parentId version } } }");

        var items = data["categories"]!["items"]!.AsArray();
        var ids = items.Select(c => (int)c!["id"]!).ToList();
        Assert.True(ids.IndexOf(parentId) < ids.IndexOf(childId), "ordered by name");
        var child = items.Single(c => (int)c!["id"]! == childId)!;
        Assert.Equal(parentId, (int)child["parentId"]!);
        Assert.Equal(0, (int)child["version"]!);
        Assert.True((int)data["categories"]!["totalCount"]! >= 2);
    }

    [Fact]
    public async Task Products_AreFilteredByCategory_AndCarryTheirCategoryAsASubgraph()
    {
        var categoryName = Unique("phones");
        var categoryId = await CreateCategoryAsync(categoryName);
        var otherCategoryId = await CreateCategoryAsync();
        var productId = await CreateProductAsync(categoryId);
        await CreateProductAsync(otherCategoryId);

        var data = await _client.DataAsync(ProductsOfCategory, new { categoryId });

        var page = data["products"]!;
        Assert.Equal(1, (int)page["totalCount"]!);
        var product = Assert.Single(page["items"]!.AsArray())!;
        Assert.Equal(productId, (int)product["id"]!);
        Assert.Equal(categoryId, (int)product["category"]!["id"]!);
        Assert.Equal(categoryName, (string)product["category"]!["name"]!);
    }

    [Fact]
    public async Task Products_ArePaged_WithSkipAndTake()
    {
        var categoryId = await CreateCategoryAsync();
        foreach (var name in new[] { "p1", "p2", "p3", "p4", "p5" })
        {
            await CreateProductAsync(categoryId, name);
        }

        var first = (await _client.DataAsync(ProductsOfCategory, new { categoryId, skip = 0, take = 2 }))["products"]!;
        var last = (await _client.DataAsync(ProductsOfCategory, new { categoryId, skip = 4, take = 2 }))["products"]!;

        Assert.Equal(5, (int)first["totalCount"]!);
        Assert.Equal(["p1", "p2"], first["items"]!.AsArray().Select(p => (string)p!["name"]!));
        Assert.True((bool)first["pageInfo"]!["hasNextPage"]!);
        Assert.False((bool)first["pageInfo"]!["hasPreviousPage"]!);
        Assert.Equal(["p5"], last["items"]!.AsArray().Select(p => (string)p!["name"]!));
        Assert.False((bool)last["pageInfo"]!["hasNextPage"]!);
    }

    [Fact]
    public async Task Products_PageLargerThanTheMaximum_IsRejected()
    {
        var result = await _client.GraphQLAsync("{ products(take: 101) { items { id } } }");

        Assert.Equal(["HC0051"], result.ErrorCodes());
        Assert.True(result["data"]?["products"] is null);
    }

    [Fact]
    public async Task AddProduct_ReturnsTheProductWithItsCategory_AndRestSeesIt()
    {
        var categoryId = await CreateCategoryAsync();

        var product = (await _client.DataAsync(AddProduct, new { name = "Phone", categoryId, price = 499.99m }))["addProduct"]!;

        Assert.Equal(("Phone", 499.99m, 3, 0), ((string)product["name"]!, (decimal)product["price"]!, (int)product["amount"]!, (int)product["version"]!));
        Assert.Equal(categoryId, (int)product["category"]!["id"]!);
        var rest = await _client.GetAsync(new Uri($"/api/v1/products/{(int)product["id"]!}", UriKind.Relative));
        Assert.True(rest.IsSuccessStatusCode);
    }

    [Fact]
    public async Task UpdateCategoryAndProduct_ChangeThemAndRaiseTheVersion()
    {
        var categoryId = await CreateCategoryAsync();
        var productId = await CreateProductAsync(categoryId);

        var category = (await _client.DataAsync(
            "mutation($id: Int!) { updateCategory(input: { id: $id, name: \"Renamed\", expectedVersion: 0 }) { name version } }",
            new { id = categoryId }))["updateCategory"]!;
        var product = (await _client.DataAsync(
            """
            mutation($id: Int!, $categoryId: Int!) {
              updateProduct(input: { id: $id, name: "Changed", categoryId: $categoryId, price: 1.5, amount: 7, expectedVersion: 0 }) {
                name price amount version category { name }
              }
            }
            """,
            new { id = productId, categoryId }))["updateProduct"]!;

        Assert.Equal(("Renamed", 1), ((string)category["name"]!, (int)category["version"]!));
        Assert.Equal(("Changed", 1.5m, 7, 1), ((string)product["name"]!, (decimal)product["price"]!, (int)product["amount"]!, (int)product["version"]!));
        Assert.Equal("Renamed", (string)product["category"]!["name"]!);
    }

    [Fact]
    public async Task UpdateProduct_WithAStaleVersion_FailsWithPreconditionFailed()
    {
        var categoryId = await CreateCategoryAsync();
        var productId = await CreateProductAsync(categoryId);

        var result = await _client.GraphQLAsync(
            "mutation($id: Int!, $c: Int!) { updateProduct(input: { id: $id, name: \"x\", categoryId: $c, price: 1, amount: 1, expectedVersion: 5 }) { id } }",
            new { id = productId, c = categoryId });

        Assert.Equal([CatalogErrorCodes.PreconditionFailed], result.ErrorCodes());
    }

    [Fact]
    public async Task AddProduct_ToAMissingCategory_FailsWithValidationFailed()
    {
        var result = await _client.GraphQLAsync(AddProduct, new { name = "Ghost", categoryId = int.MaxValue, price = 1m });

        Assert.Equal([CatalogErrorCodes.ValidationFailed], result.ErrorCodes());
        Assert.Contains("does not exist", (string)result["errors"]![0]!["message"]!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DeleteProduct_RemovesIt()
    {
        var categoryId = await CreateCategoryAsync();
        var productId = await CreateProductAsync(categoryId);

        var data = await _client.DataAsync("mutation($id: Int!) { deleteProduct(id: $id) }", new { id = productId });

        Assert.Equal(productId, (int)data["deleteProduct"]!);
        var left = await _client.DataAsync(ProductsOfCategory, new { categoryId });
        Assert.Equal(0, (int)left["products"]!["totalCount"]!);
        var again = await _client.GraphQLAsync("mutation($id: Int!) { deleteProduct(id: $id) }", new { id = productId });
        Assert.Equal([CatalogErrorCodes.NotFound], again.ErrorCodes());
    }

    [Fact]
    public async Task DeleteCategory_RemovesItTogetherWithItsProducts()
    {
        var categoryId = await CreateCategoryAsync();
        var keptCategoryId = await CreateCategoryAsync();
        await CreateProductAsync(categoryId);
        await CreateProductAsync(categoryId);
        var keptProductId = await CreateProductAsync(keptCategoryId);

        var data = await _client.DataAsync("mutation($id: Int!) { deleteCategory(id: $id) }", new { id = categoryId });

        Assert.Equal(categoryId, (int)data["deleteCategory"]!);
        using var scope = _factory.Services.CreateScope();
        await using var context = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<CatalogDbContext>>().CreateDbContextAsync();
        Assert.False(context.Categories.Any(c => c.Id == categoryId));
        Assert.False(context.Products.Any(p => p.CategoryId == categoryId));
        Assert.True(context.Products.Any(p => p.Id == keptProductId));
    }

    [Fact]
    public async Task DeleteCategory_WithSubcategories_FailsWithConflict_AndKeepsEverything()
    {
        var parentId = await CreateCategoryAsync();
        await CreateCategoryAsync(parentId: parentId);
        await CreateProductAsync(parentId);

        var result = await _client.GraphQLAsync("mutation($id: Int!) { deleteCategory(id: $id) }", new { id = parentId });

        Assert.Equal([CatalogErrorCodes.Conflict], result.ErrorCodes());
        var left = await _client.DataAsync(ProductsOfCategory, new { categoryId = parentId });
        Assert.Equal(1, (int)left["products"]!["totalCount"]!);
    }

    [Fact]
    public async Task MutationThroughGraphQL_EvictsTheCachedRestList()
    {
        var categoryId = await CreateCategoryAsync();
        var listUrl = new Uri($"/api/v1/products?categoryId={categoryId}", UriKind.Relative);
        Assert.Empty((await _client.GetFromJsonAsync<JsonObject>(listUrl))!["items"]!.AsArray());

        await CreateProductAsync(categoryId);

        Assert.Single((await _client.GetFromJsonAsync<JsonObject>(listUrl))!["items"]!.AsArray());
    }
}
