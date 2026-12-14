using System.Net.Http.Json;
using System.Text.Json.Nodes;
using CartService.IntegrationTests.Api;
using CatalogService.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Shop.BuildingBlocks;

namespace CartService.IntegrationTests.Messaging;

/// <summary>
/// The listener as the running Cart API has it registered: an event from the catalog changes what clients see
/// in their carts. The broker itself is covered by <c>CatalogToCartOverServiceBusTests</c> in CatalogCart.EndToEndTests.
/// </summary>
public sealed class ProductUpdatedListenerTests : IDisposable
{
    private readonly CartApiFactory _factory = new();
    private readonly HttpClient _client;

    public ProductUpdatedListenerTests() => _client = _factory.CreateClient();

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private async Task DeliverAsync(ProductUpdated productUpdated)
    {
        using var scope = _factory.Services.CreateScope();
        foreach (var consumer in scope.ServiceProvider.GetServices<IIntegrationEventConsumer<ProductUpdated>>())
        {
            await consumer.HandleAsync(productUpdated, CancellationToken.None);
        }
    }

    private async Task<JsonObject> LineAsync(string key, int itemId)
    {
        var cart = (await _client.GetFromJsonAsync<JsonObject>(new Uri($"/api/v1/carts/{key}", UriKind.Relative)))!;
        return cart["items"]!.AsArray().Select(i => i!.AsObject()).Single(i => (int)i["id"]! == itemId);
    }

    [Fact]
    public async Task ProductUpdated_ChangesNameAndPriceOfTheItemInEveryCart_AndKeepsTheQuantity()
    {
        await _client.PostAsJsonAsync("/api/v1/carts/alice/items", new { id = 7, name = "Phone", price = 499.99m, quantity = 2 });
        await _client.PostAsJsonAsync("/api/v1/carts/bob/items", new { id = 7, name = "Phone", price = 499.99m, quantity = 1 });

        await DeliverAsync(new ProductUpdated(7, 1, "Phone X", null, new Uri("https://cdn.example.com/x.png"), 3, 549.00m, 10));

        var alice = await LineAsync("alice", 7);
        Assert.Equal(("Phone X", 549.00m, 2), ((string)alice["name"]!, (decimal)alice["price"]!, (int)alice["quantity"]!));
        Assert.Equal("https://cdn.example.com/x.png", (string)alice["image"]!);
        Assert.Equal(549.00m, (decimal)(await LineAsync("bob", 7))["price"]!);
    }

    [Fact]
    public async Task TheSameEventDeliveredTwice_OrAnOlderOneAfterIt_DoesNotUndoTheNewestChange()
    {
        await _client.PostAsJsonAsync("/api/v1/carts/alice/items", new { id = 7, name = "Phone", price = 499.99m, quantity = 1 });
        var newest = new ProductUpdated(7, 2, "Phone v2", null, null, 3, 520m, 10);

        await DeliverAsync(newest);
        await DeliverAsync(newest);
        await DeliverAsync(new ProductUpdated(7, 1, "Phone v1", null, null, 3, 510m, 10));

        Assert.Equal("Phone v2", (string)(await LineAsync("alice", 7))["name"]!);
    }
}
