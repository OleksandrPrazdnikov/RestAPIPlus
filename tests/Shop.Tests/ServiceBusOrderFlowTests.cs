using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Shop.Tests;

/// <summary>
/// Runs only when a Service Bus is reachable: set SHOP_SERVICEBUS_CONNECTION_STRING, for example to the
/// local emulator started with <c>docker compose up -d</c> (see docs/en/06-messaging.md). Skipped otherwise.
/// </summary>
public sealed class ServiceBusEmulatorFactAttribute : FactAttribute
{
    public const string ConnectionStringVariable = "SHOP_SERVICEBUS_CONNECTION_STRING";

    public ServiceBusEmulatorFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ConnectionStringVariable)))
        {
            Skip = $"Set {ConnectionStringVariable} to run against Azure Service Bus or its emulator.";
        }
    }
}

/// <summary>The API with events going through the real broker (topic shop-events, subscription shop-tests).</summary>
public sealed class ServiceBusShopApiFactory : ShopApiFactory
{
    protected override IReadOnlyDictionary<string, string?> Settings { get; } = new Dictionary<string, string?>
    {
        ["Messaging:Transport"] = "AzureServiceBus",
        ["Messaging:AzureServiceBus:ConnectionString"] = Environment.GetEnvironmentVariable(ServiceBusEmulatorFactAttribute.ConnectionStringVariable),
        ["Messaging:AzureServiceBus:SubscriptionName"] = "shop-tests",
        ["Ordering:Database"] = ":memory:",
    };
}

/// <summary>Same order flow as <see cref="OrderFlowTests"/>, but every event makes a round trip through Service Bus.</summary>
public sealed class ServiceBusOrderFlowTests(ServiceBusShopApiFactory factory) : IClassFixture<ServiceBusShopApiFactory>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly HttpClient _customer = factory.CreateClientFor("alice", "customer");
    private readonly HttpClient _staff = factory.CreateClientFor("olga", "backoffice", "warehouse", "reporting");
    private readonly HttpClient _courier = factory.CreateClientFor("ivan", "courier");

    [ServiceBusEmulatorFact]
    public async Task Order_is_reserved_confirmed_and_delivered_through_the_broker()
    {
        var product = await CreateProductWithStock(price: 7m, stock: 3);

        var placed = await PlaceOrder(product.Id, quantity: 2);
        // With a broker the answer is asynchronous: the order starts as Placed and Warehouse reserves it a moment later.
        Assert.True(placed.Status is "Placed" or "Reserved", placed.Status);
        await WaitForOrderStatus(placed.Id, "Reserved");

        (await _staff.PostAsync($"/api/backoffice/orders/{placed.Id}/confirm", null)).EnsureSuccessStatusCode();
        var shipment = await Eventually(async () =>
            (await _courier.GetFromJsonAsync<List<ShipmentResponse>>("/api/courier/shipments", Json))!.SingleOrDefault(s => s.OrderId == placed.Id));

        (await _courier.PostAsync($"/api/courier/shipments/{shipment.Id}/pickup", null)).EnsureSuccessStatusCode();
        (await _courier.PostAsync($"/api/courier/shipments/{shipment.Id}/deliver", null)).EnsureSuccessStatusCode();

        await WaitForOrderStatus(placed.Id, "Delivered");
    }

    [ServiceBusEmulatorFact]
    public async Task Order_is_cancelled_through_the_broker_when_stock_is_insufficient()
    {
        var product = await CreateProductWithStock(price: 5m, stock: 1);

        var placed = await PlaceOrder(product.Id, quantity: 2);

        await WaitForOrderStatus(placed.Id, "Cancelled");
    }

    private Task<OrderResponse> WaitForOrderStatus(Guid orderId, string status) =>
        Eventually(async () =>
        {
            var order = await _customer.GetFromJsonAsync<OrderResponse>($"/api/orders/{orderId}", Json);
            return order!.Status == status ? order : null;
        });

    private static async Task<T> Eventually<T>(Func<Task<T?>> probe)
        where T : class
    {
        using var cts = new CancellationTokenSource(Timeout);
        while (true)
        {
            if (await probe() is { } result)
            {
                return result;
            }

            await Task.Delay(200, cts.Token);
        }
    }

    private async Task<ProductResponse> CreateProductWithStock(decimal price, int stock)
    {
        var created = await _staff.PostAsJsonAsync("/api/catalog/products", new { name = $"Test {Guid.NewGuid():N}", price });
        created.EnsureSuccessStatusCode();
        var product = (await created.Content.ReadFromJsonAsync<ProductResponse>(Json))!;
        (await _staff.PostAsJsonAsync($"/api/warehouse/stock/{product.Id}/receipts", new { quantity = stock })).EnsureSuccessStatusCode();
        return product;
    }

    private async Task<OrderResponse> PlaceOrder(Guid productId, int quantity)
    {
        var response = await _customer.PostAsJsonAsync("/api/orders", new
        {
            deliveryAddress = "Kyiv, Khreshchatyk 1",
            items = new[] { new { productId, quantity } },
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<OrderResponse>(Json))!;
    }

    private sealed record ProductResponse(Guid Id, string Name, decimal Price);

    private sealed record OrderResponse(Guid Id, string Status, decimal Total);

    private sealed record ShipmentResponse(Guid Id, Guid OrderId, string Status);
}
