using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using CatalogService.IntegrationTests.GraphQL;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RestAPIPlus.Tests;
using Shop.BuildingBlocks;

namespace CatalogService.IntegrationTests.Messaging;

/// <summary>The real API with the broker replaced by <see cref="RecordingEventBus"/> and a fast outbox relay.</summary>
public sealed class CatalogPublishingApiFactory(string connectionString, RecordingEventBus bus) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Catalog", connectionString);
        builder.UseSetting("Messaging:Transport", "InProcess");
        builder.UseSetting("Messaging:Outbox:PollingInterval", "00:00:00.100");
        builder.UseSetting("Messaging:Outbox:RetryDelay", "00:00:00");
        builder.UseTestJwt();
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IEventBus>();
            services.AddSingleton<IEventBus>(bus);
        });
    }

    protected override void ConfigureClient(HttpClient client)
    {
        base.ConfigureClient(client);
        client.WithRoles(TestJwt.Admin, TestJwt.Manager);
    }
}

/// <summary>What a client of the Catalog API triggers: every product change reaches the broker, also after an outage.</summary>
public sealed class CatalogApiPublishingTests : IClassFixture<CatalogDatabaseFixture>, IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    private readonly RecordingEventBus _bus = new();
    private readonly CatalogPublishingApiFactory _factory;
    private readonly HttpClient _client;

    public CatalogApiPublishingTests(CatalogDatabaseFixture database)
    {
        _factory = new CatalogPublishingApiFactory(database.ConnectionString, _bus);
        _client = _factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private async Task<(int Id, int CategoryId)> CreateProductAsync()
    {
        var category = await _client.PostAsJsonAsync("/api/v1/categories", new { name = $"cat-{Guid.NewGuid():N}"[..20] });
        var categoryId = (int)(await category.Content.ReadFromJsonAsync<JsonObject>())!["id"]!;
        var product = await _client.PostAsJsonAsync("/api/v1/products", new { name = "Mug", categoryId, price = 10m, amount = 3 });
        Assert.Equal(HttpStatusCode.Created, product.StatusCode);
        return ((int)(await product.Content.ReadFromJsonAsync<JsonObject>())!["id"]!, categoryId);
    }

    private async Task PutAsync(int id, int categoryId, string name, decimal price)
    {
        var response = await _client.PutAsJsonAsync($"/api/v1/products/{id}", new { name, categoryId, price, amount = 3 });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task PutOfAProduct_PublishesProductUpdated_BeforeTheResponseIsSent()
    {
        var (id, categoryId) = await CreateProductAsync();

        await PutAsync(id, categoryId, "Big mug", 19.99m);

        var published = Assert.Single(_bus.ProductUpdates(id));
        Assert.Equal(("Big mug", 19.99m, categoryId, 1), (published.Name, published.Price, published.CategoryId, published.Version));
    }

    [Fact]
    public async Task UpdateProductThroughGraphQL_PublishesProductUpdated_AsThePutDoes()
    {
        var (id, categoryId) = await CreateProductAsync();

        await _client.DataAsync(
            "mutation($id: Int!, $c: Int!) { updateProduct(input: { id: $id, name: \"GraphQL mug\", categoryId: $c, price: 12.5, amount: 3 }) { version } }",
            new { id, c = categoryId });

        var published = Assert.Single(_bus.ProductUpdates(id));
        Assert.Equal(("GraphQL mug", 12.5m, categoryId, 1), (published.Name, published.Price, published.CategoryId, published.Version));
    }

    [Fact]
    public async Task PutDuringABrokerOutage_Succeeds_AndTheRelayPublishesTheChangeOnceTheBrokerIsBack()
    {
        var (id, categoryId) = await CreateProductAsync();
        _bus.FailWith = new InvalidOperationException("Service Bus is unreachable");

        await PutAsync(id, categoryId, "Mug during outage", 11m);
        Assert.Empty(_bus.ProductUpdates(id));

        _bus.FailWith = null;
        var deadline = DateTime.UtcNow + Timeout;
        while (_bus.ProductUpdates(id).Count == 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(100);
        }

        Assert.Equal("Mug during outage", Assert.Single(_bus.ProductUpdates(id)).Name);
    }
}
