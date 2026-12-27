using RestAPIPlus.Tests;

namespace CatalogService.IntegrationTests.GraphQL;

/// <summary>The roles of the REST API apply to GraphQL: reading needs any valid token, changing needs the admin role.</summary>
public sealed class CatalogGraphQLAuthorizationTests : IClassFixture<CatalogDatabaseFixture>, IDisposable
{
    private const string NotAuthenticated = "AUTH_NOT_AUTHENTICATED";
    private const string NotAuthorized = "AUTH_NOT_AUTHORIZED";

    private readonly CatalogGraphQLFactory _factory;
    private readonly HttpClient _admin;

    public CatalogGraphQLAuthorizationTests(CatalogDatabaseFixture database)
    {
        _factory = new CatalogGraphQLFactory(database.ConnectionString);
        _admin = _factory.CreateClient();
    }

    public void Dispose()
    {
        _admin.Dispose();
        _factory.Dispose();
    }

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..20];

    private async Task<(int CategoryId, int ProductId)> CreateCategoryWithProductAsync()
    {
        var categoryId = (int)(await _admin.DataAsync(
            "mutation($n: String!) { addCategory(input: { name: $n }) { id } }", new { n = Unique("cat") }))["addCategory"]!["id"]!;
        var productId = (int)(await _admin.DataAsync(
            "mutation($n: String!, $c: Int!) { addProduct(input: { name: $n, categoryId: $c, price: 5, amount: 1 }) { id } }",
            new { n = Unique("prod"), c = categoryId }))["addProduct"]!["id"]!;
        return (categoryId, productId);
    }

    private static IEnumerable<(string Query, object Variables)> EveryChange(int categoryId, int productId) =>
    [
        ("mutation { addCategory(input: { name: \"hacked\" }) { id } }", new { }),
        ("mutation($id: Int!) { updateCategory(input: { id: $id, name: \"hacked\" }) { id } }", new { id = categoryId }),
        ("mutation($id: Int!) { deleteCategory(id: $id) }", new { id = categoryId }),
        ("mutation($c: Int!) { addProduct(input: { name: \"hacked\", categoryId: $c, price: 1, amount: 1 }) { id } }", new { c = categoryId }),
        ("mutation($id: Int!, $c: Int!) { updateProduct(input: { id: $id, name: \"hacked\", categoryId: $c, price: 0.01, amount: 1 }) { id } }",
            new { id = productId, c = categoryId }),
        ("mutation($id: Int!) { deleteProduct(id: $id) }", new { id = productId }),
    ];

    [Theory]
    [InlineData("{ categories { items { id } } }")]
    [InlineData("{ products { items { id } } }")]
    public async Task Read_WithoutToken_FailsWithNotAuthenticated(string query)
    {
        using var anonymous = _factory.CreateClient().WithToken(null);

        var result = await anonymous.GraphQLAsync(query);

        Assert.Equal([NotAuthenticated], result.ErrorCodes());
    }

    [Theory]
    [InlineData(TestJwt.StoreCustomer)]
    [InlineData(TestJwt.Manager)]
    [InlineData(TestJwt.Admin)]
    public async Task Read_IsOpenToEveryRole(string role)
    {
        var (categoryId, _) = await CreateCategoryWithProductAsync();
        using var client = _factory.CreateClient().WithRoles(role);

        var data = await client.DataAsync(
            "query($c: Int) { categories { totalCount } products(categoryId: $c) { items { name category { name } } } }", new { c = categoryId });

        Assert.Single(data["products"]!["items"]!.AsArray());
    }

    [Fact]
    public async Task Changes_WithoutToken_FailWithNotAuthenticated()
    {
        var (categoryId, productId) = await CreateCategoryWithProductAsync();
        using var anonymous = _factory.CreateClient().WithToken(null);

        foreach (var (query, variables) in EveryChange(categoryId, productId))
        {
            Assert.Equal([NotAuthenticated], (await anonymous.GraphQLAsync(query, variables)).ErrorCodes());
        }
    }

    [Theory]
    [InlineData(TestJwt.StoreCustomer)]
    [InlineData(TestJwt.Manager)]
    public async Task Changes_WithoutAdminRole_FailWithNotAuthorized_AndChangeNothing(string role)
    {
        var (categoryId, productId) = await CreateCategoryWithProductAsync();
        using var client = _factory.CreateClient().WithRoles(role);

        foreach (var (query, variables) in EveryChange(categoryId, productId))
        {
            Assert.Equal([NotAuthorized], (await client.GraphQLAsync(query, variables)).ErrorCodes());
        }

        var products = await _admin.DataAsync("query($c: Int) { products(categoryId: $c) { items { id name } } }", new { c = categoryId });
        var product = Assert.Single(products["products"]!["items"]!.AsArray())!;
        Assert.Equal(productId, (int)product["id"]!);
        Assert.StartsWith("prod-", (string)product["name"]!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ForgedToken_FailsWithNotAuthenticated()
    {
        using var client = _factory.CreateClient().WithToken(TestJwt.CreateForgedToken(TestJwt.Admin));

        var result = await client.GraphQLAsync("mutation { addCategory(input: { name: \"forged\" }) { id } }");

        Assert.Equal([NotAuthenticated], result.ErrorCodes());
    }
}
