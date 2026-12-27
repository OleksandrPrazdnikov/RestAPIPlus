using System.Text.RegularExpressions;

namespace CatalogService.IntegrationTests.GraphQL;

/// <summary>
/// What a GraphQL query costs the database: the number of SQL commands (no 1+N for the categories of the products)
/// and the columns they read (only the selected fields). A database of its own, so nothing else adds rows.
/// </summary>
public sealed partial class CatalogGraphQLPerformanceTests : IClassFixture<CatalogDatabaseFixture>, IDisposable
{
    private readonly CatalogGraphQLFactory _factory;
    private readonly HttpClient _client;

    public CatalogGraphQLPerformanceTests(CatalogDatabaseFixture database)
    {
        _factory = new CatalogGraphQLFactory(database.ConnectionString);
        _client = _factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [GeneratedRegex(@"FROM \[Categories\]", RegexOptions.IgnoreCase)]
    private static partial Regex FromCategories();

    [GeneratedRegex(@"FROM \[Products\]", RegexOptions.IgnoreCase)]
    private static partial Regex FromProducts();

    private async Task SeedAsync(int categories, int productsPerCategory)
    {
        for (var c = 0; c < categories; c++)
        {
            var categoryId = (int)(await _client.DataAsync(
                "mutation($n: String!) { addCategory(input: { name: $n }) { id } }", new { n = $"perf-cat-{c}-{Guid.NewGuid():N}"[..20] }))["addCategory"]!["id"]!;
            for (var p = 0; p < productsPerCategory; p++)
            {
                await _client.DataAsync(
                    "mutation($n: String!, $c: Int!) { addProduct(input: { name: $n, categoryId: $c, price: 1, amount: 1, description: \"long text\" }) { id } }",
                    new { n = $"perf-prod-{c}-{p}", c = categoryId });
            }
        }
    }

    private async Task<IReadOnlyList<string>> SqlOfAsync(string query)
    {
        _factory.Sql.Clear();
        await _client.DataAsync(query);

        // Every command is awaited (ToListAsync, CountAsync): none blocks a thread of the server.
        Assert.Equal(0, _factory.Sql.BlockingCommands);
        return _factory.Sql.Commands;
    }

    [Fact]
    public async Task CategoriesOfAPageOfProducts_AreLoadedWithOneBatchedQuery()
    {
        await SeedAsync(categories: 4, productsPerCategory: 3);

        var sql = await SqlOfAsync("{ products(take: 50) { items { id name category { id name } } } }");

        // One query for the page of products, one for all their categories, instead of 1 + 12.
        Assert.Equal(2, sql.Count);
        Assert.Single(sql, FromProducts().IsMatch);
        var categoryQuery = Assert.Single(sql, FromCategories().IsMatch);
        Assert.Contains(" IN ", categoryQuery, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ProductsQuery_ReadsOnlyTheSelectedColumns_AndPagesInTheDatabase()
    {
        await SeedAsync(categories: 1, productsPerCategory: 3);

        var sql = await SqlOfAsync("{ products(skip: 1, take: 2) { items { name } } }");

        var query = Assert.Single(sql);
        Assert.Contains("[Name]", query, StringComparison.Ordinal);
        Assert.Contains("[CategoryId]", query, StringComparison.Ordinal);
        Assert.DoesNotContain("[Description]", query, StringComparison.Ordinal);
        Assert.DoesNotContain("[Price]", query, StringComparison.Ordinal);
        Assert.Contains("OFFSET", query, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("FETCH", query, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TotalCount_IsOneCountQuery_OnlyWhenAskedFor()
    {
        await SeedAsync(categories: 1, productsPerCategory: 2);

        var withCount = await SqlOfAsync("{ products(take: 1) { totalCount items { id } } }");
        var withoutCount = await SqlOfAsync("{ products(take: 1) { items { id } } }");

        Assert.Equal(2, withCount.Count);
        Assert.Contains(withCount, s => s.Contains("COUNT(", StringComparison.OrdinalIgnoreCase));
        Assert.Single(withoutCount);
    }

    [Fact]
    public async Task CategoriesAndProductsInOneRequest_DoNotShareADbContext()
    {
        await SeedAsync(categories: 2, productsPerCategory: 2);

        // Root fields run in parallel; each gets a context of its own, so there is no "second operation" error.
        var data = await _client.DataAsync("{ categories { items { id } } products { items { id category { name } } } }");

        Assert.Equal(2, data["categories"]!["items"]!.AsArray().Count);
        Assert.Equal(4, data["products"]!["items"]!.AsArray().Count);
    }
}
