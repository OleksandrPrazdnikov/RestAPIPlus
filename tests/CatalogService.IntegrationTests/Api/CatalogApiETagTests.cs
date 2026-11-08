using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace CatalogService.IntegrationTests.Api;

/// <summary>ETag on reads and If-Match on changes: a client cannot overwrite what it has not seen.</summary>
public sealed class CatalogApiETagTests : IClassFixture<CatalogDatabaseFixture>, IDisposable
{
    private readonly CatalogApiFactory _factory;
    private readonly HttpClient _client;

    public CatalogApiETagTests(CatalogDatabaseFixture database)
    {
        _factory = new CatalogApiFactory(database.ConnectionString);
        _client = _factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private static Uri Url(string path) => new(path, UriKind.Relative);

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..20];

    private async Task<int> CreateCategoryAsync() =>
        (int)(await (await _client.PostAsJsonAsync(Url("/api/v1/categories"), new { name = Unique("cat") })).Content.ReadFromJsonAsync<JsonObject>())!["id"]!;

    private async Task<int> CreateProductAsync(int categoryId) =>
        (int)(await (await _client.PostAsJsonAsync(Url("/api/v1/products"), new { name = "Mug", categoryId, price = 1m, amount = 1 })).Content.ReadFromJsonAsync<JsonObject>())!["id"]!;

    private static string ETagOf(HttpResponseMessage response) => response.Headers.ETag!.Tag;

    private async Task<HttpResponseMessage> PutProductAsync(int id, int categoryId, string name, string? ifMatch)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, Url($"/api/v1/products/{id}"))
        {
            Content = JsonContent.Create(new { name, categoryId, price = 2m, amount = 2 }),
        };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return await _client.SendAsync(request);
    }

    private async Task<HttpResponseMessage> DeleteAsync(string path, string? ifMatch)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, Url(path));
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return await _client.SendAsync(request);
    }

    [Fact]
    public async Task Get_ReturnsTheVersionAsETag_AndCreateStartsAtZero()
    {
        var categoryId = await CreateCategoryAsync();
        var created = await _client.PostAsJsonAsync(Url("/api/v1/products"), new { name = "Mug", categoryId, price = 1m, amount = 1 });
        var id = (int)(await created.Content.ReadFromJsonAsync<JsonObject>())!["id"]!;

        var read = await _client.GetAsync(Url($"/api/v1/products/{id}"));

        Assert.Equal("\"0\"", ETagOf(created));
        Assert.Equal("\"0\"", ETagOf(read));
    }

    [Fact]
    public async Task Put_WithCurrentETag_Succeeds_AndReturnsTheNextETag()
    {
        var categoryId = await CreateCategoryAsync();
        var id = await CreateProductAsync(categoryId);
        var tag = ETagOf(await _client.GetAsync(Url($"/api/v1/products/{id}")));

        var first = await PutProductAsync(id, categoryId, "First", tag);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("\"1\"", ETagOf(first));
        Assert.Equal("\"1\"", ETagOf(await _client.GetAsync(Url($"/api/v1/products/{id}"))));
    }

    [Fact]
    public async Task Put_WithStaleETag_Returns412AndLeavesTheProductAlone()
    {
        var categoryId = await CreateCategoryAsync();
        var id = await CreateProductAsync(categoryId);
        var staleTag = ETagOf(await _client.GetAsync(Url($"/api/v1/products/{id}")));
        await PutProductAsync(id, categoryId, "Changed by someone else", staleTag);

        var response = await PutProductAsync(id, categoryId, "My overwrite", staleTag);

        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
        var stored = (await _client.GetFromJsonAsync<JsonObject>(Url($"/api/v1/products/{id}")))!;
        Assert.Equal("Changed by someone else", (string)stored["name"]!);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("*")]
    public async Task Put_WithoutIfMatchOrWithStar_ReplacesWhateverIsStored(string? ifMatch)
    {
        var categoryId = await CreateCategoryAsync();
        var id = await CreateProductAsync(categoryId);
        await PutProductAsync(id, categoryId, "Newer", null);

        var response = await PutProductAsync(id, categoryId, "Forced", ifMatch);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("\"abc\"")]
    [InlineData("\"-1\"")]
    [InlineData("garbage")]
    public async Task Put_WithAnETagThatIsNotOurs_Returns412(string ifMatch)
    {
        var categoryId = await CreateCategoryAsync();
        var id = await CreateProductAsync(categoryId);

        var response = await PutProductAsync(id, categoryId, "Nope", ifMatch);

        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
    }

    [Fact]
    public async Task Put_AcceptsAWeakETagToo()
    {
        var categoryId = await CreateCategoryAsync();
        var id = await CreateProductAsync(categoryId);

        var response = await PutProductAsync(id, categoryId, "Weak", "W/\"0\"");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Delete_WithStaleETag_Returns412_AndWithCurrentETagSucceeds()
    {
        var categoryId = await CreateCategoryAsync();
        var id = await CreateProductAsync(categoryId);
        var staleTag = ETagOf(await _client.GetAsync(Url($"/api/v1/products/{id}")));
        var updated = await PutProductAsync(id, categoryId, "Changed", staleTag);

        var stale = await DeleteAsync($"/api/v1/products/{id}", staleTag);
        var current = await DeleteAsync($"/api/v1/products/{id}", ETagOf(updated));

        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, current.StatusCode);
    }

    [Fact]
    public async Task Category_StaleETag_Returns412OnPutAndDelete_CurrentETagWorks()
    {
        var id = await CreateCategoryAsync();
        var staleTag = ETagOf(await _client.GetAsync(Url($"/api/v1/categories/{id}")));
        using var rename = new HttpRequestMessage(HttpMethod.Put, Url($"/api/v1/categories/{id}")) { Content = JsonContent.Create(new { name = "Renamed" }) };
        rename.Headers.TryAddWithoutValidation("If-Match", staleTag);
        var renamed = await _client.SendAsync(rename);

        using var overwrite = new HttpRequestMessage(HttpMethod.Put, Url($"/api/v1/categories/{id}")) { Content = JsonContent.Create(new { name = "Overwrite" }) };
        overwrite.Headers.TryAddWithoutValidation("If-Match", staleTag);
        var stale = await _client.SendAsync(overwrite);
        var staleDelete = await DeleteAsync($"/api/v1/categories/{id}", staleTag);
        var currentDelete = await DeleteAsync($"/api/v1/categories/{id}", ETagOf(renamed));

        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, staleDelete.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, currentDelete.StatusCode);
    }

    [Fact]
    public async Task Put_ToAMissingResourceWithIfMatch_Returns404()
    {
        var categoryId = await CreateCategoryAsync();

        var response = await PutProductAsync(int.MaxValue, categoryId, "Ghost", "\"0\"");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ConcurrentUnconditionalUpdates_NeverBothSucceedSilently_OrCorruptTheVersion()
    {
        var categoryId = await CreateCategoryAsync();
        var id = await CreateProductAsync(categoryId);

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => PutProductAsync(id, categoryId, $"Writer {i}", null)));

        Assert.All(responses, r => Assert.True(r.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict, r.StatusCode.ToString()));
        var succeeded = responses.Count(r => r.StatusCode == HttpStatusCode.OK);
        Assert.True(succeeded >= 1);
        Assert.Equal($"\"{succeeded}\"", ETagOf(await _client.GetAsync(Url($"/api/v1/products/{id}"))));
    }
}
