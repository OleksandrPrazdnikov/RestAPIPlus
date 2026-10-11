using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Shop.Tests;

/// <summary>End-to-end flow across all four clients from the diagram, through one API.</summary>
public sealed class OrderFlowTests(ShopApiFactory factory) : IClassFixture<ShopApiFactory>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly HttpClient _anonymous = factory.CreateClient();
    private readonly HttpClient _customer = factory.CreateClientFor("alice", "customer");
    private readonly HttpClient _staff = factory.CreateClientFor("olga", "backoffice", "warehouse", "reporting");
    private readonly HttpClient _courier = factory.CreateClientFor("ivan", "courier");

    [Fact]
    public async Task Order_goes_from_online_shop_through_back_office_and_warehouse_to_courier()
    {
        var product = await CreateProductWithStock(price: 12.50m, stock: 5);

        var placed = await PlaceOrder(product.Id, quantity: 2);
        Assert.Equal("Reserved", placed.Status);
        Assert.Equal(25.00m, placed.Total);
        Assert.Equal(3, (await Stock(product.Id)).Available);

        var confirm = await _staff.PostAsync($"/api/backoffice/orders/{placed.Id}/confirm", null);
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        var stock = await Stock(product.Id);
        Assert.Equal((3, 0), (stock.OnHand, stock.Reserved));

        var shipments = await _courier.GetFromJsonAsync<List<ShipmentResponse>>("/api/courier/shipments", Json);
        var shipment = Assert.Single(shipments!, s => s.OrderId == placed.Id);
        (await _courier.PostAsync($"/api/courier/shipments/{shipment.Id}/pickup", null)).EnsureSuccessStatusCode();
        (await _courier.PostAsync($"/api/courier/shipments/{shipment.Id}/deliver", null)).EnsureSuccessStatusCode();

        var order = await _customer.GetFromJsonAsync<OrderResponse>($"/api/orders/{placed.Id}", Json);
        Assert.Equal("Delivered", order!.Status);

        var report = await _staff.GetFromJsonAsync<List<DailySalesResponse>>("/api/reports/sales", Json);
        var today = Assert.Single(report!);
        Assert.True(today.Revenue >= 25.00m);
        Assert.True(today.DeliveredOrders >= 1);
    }

    [Fact]
    public async Task Order_is_cancelled_when_stock_is_insufficient()
    {
        var product = await CreateProductWithStock(price: 5m, stock: 1);

        var placed = await PlaceOrder(product.Id, quantity: 2);

        Assert.Equal("Cancelled", placed.Status);
        Assert.Equal(1, (await Stock(product.Id)).Available);
    }

    [Fact]
    public async Task Rejected_order_releases_reserved_stock()
    {
        var product = await CreateProductWithStock(price: 5m, stock: 4);
        var placed = await PlaceOrder(product.Id, quantity: 3);

        var reject = await _staff.PostAsJsonAsync($"/api/backoffice/orders/{placed.Id}/reject", new { reason = "Fraud check" });

        Assert.Equal(HttpStatusCode.OK, reject.StatusCode);
        Assert.Equal(4, (await Stock(product.Id)).Available);
    }

    [Fact]
    public async Task Confirming_twice_returns_conflict()
    {
        var product = await CreateProductWithStock(price: 5m, stock: 4);
        var placed = await PlaceOrder(product.Id, quantity: 1);

        (await _staff.PostAsync($"/api/backoffice/orders/{placed.Id}/confirm", null)).EnsureSuccessStatusCode();
        var second = await _staff.PostAsync($"/api/backoffice/orders/{placed.Id}/confirm", null);

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task Invalid_order_is_rejected_with_bad_request()
    {
        var response = await _customer.PostAsJsonAsync("/api/orders", new { deliveryAddress = "", items = Array.Empty<object>() });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Malformed_request_is_rejected_with_bad_request()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await _staff.GetAsync("/api/backoffice/orders?status=Unknown")).StatusCode);

        using var brokenJson = new StringContent("{bad", System.Text.Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.BadRequest, (await _customer.PostAsync("/api/orders", brokenJson)).StatusCode);
    }

    [Fact]
    public async Task Clients_only_reach_endpoints_of_their_role()
    {
        Assert.Equal(HttpStatusCode.OK, (await _anonymous.GetAsync("/api/catalog/products")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _anonymous.GetAsync("/api/orders")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _customer.GetAsync("/api/backoffice/orders")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _courier.GetAsync("/api/warehouse/stock")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _customer.GetAsync("/api/reports/sales")).StatusCode);
    }

    [Fact]
    public async Task Customer_cannot_read_foreign_order()
    {
        var product = await CreateProductWithStock(price: 5m, stock: 2);
        var placed = await PlaceOrder(product.Id, quantity: 1);
        var bob = factory.CreateClientFor("bob", "customer");

        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync($"/api/orders/{placed.Id}")).StatusCode);
    }

    private async Task<ProductResponse> CreateProductWithStock(decimal price, int stock)
    {
        var created = await _staff.PostAsJsonAsync("/api/catalog/products", new { name = $"Test {Guid.NewGuid():N}", price });
        created.EnsureSuccessStatusCode();
        var product = (await created.Content.ReadFromJsonAsync<ProductResponse>(Json))!;

        var receipt = await _staff.PostAsJsonAsync($"/api/warehouse/stock/{product.Id}/receipts", new { quantity = stock });
        receipt.EnsureSuccessStatusCode();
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

    private async Task<StockResponse> Stock(Guid productId)
    {
        var stock = await _staff.GetFromJsonAsync<List<StockResponse>>("/api/warehouse/stock", Json);
        return stock!.Single(s => s.ProductId == productId);
    }

    private sealed record ProductResponse(Guid Id, string Name, decimal Price);

    private sealed record OrderResponse(Guid Id, string Status, decimal Total);

    private sealed record StockResponse(Guid ProductId, int OnHand, int Reserved, int Available);

    private sealed record ShipmentResponse(Guid Id, Guid OrderId, string Status);

    private sealed record DailySalesResponse(DateOnly Date, int ConfirmedOrders, decimal Revenue, int CancelledOrders, int DeliveredOrders);
}
