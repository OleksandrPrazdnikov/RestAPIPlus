// Sample client of the gRPC API of the Cart Service: gets an access token from Keycloak and makes one call of each kind.
// Usage (the Cart Service and Keycloak must be running, see README, "gRPC API"):
//   dotnet run --project samples/Cart.GrpcClient [-- <gRPC address> [<user> <password>]]
// Defaults: http://localhost:5101 (dotnet run of the service; docker compose publishes the same port), user customer.
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using CartService.Grpc.V1;
using Grpc.Core;
using Grpc.Net.Client;

var address = args.Length > 0 ? args[0] : "http://localhost:5101";
var user = args.Length > 2 ? args[1] : "customer";
var password = args.Length > 2 ? args[2] : "Customer123!";
var tokenEndpoint = Environment.GetEnvironmentVariable("KEYCLOAK_TOKEN_ENDPOINT")
    ?? "http://localhost:8180/realms/restapiplus/protocol/openid-connect/token";

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    // Ctrl+C cancels the running call instead of killing the process: the server sees the cancellation and logs it.
    e.Cancel = true;
    cancellation.Cancel();
};
var ct = cancellation.Token;

var token = await GetTokenAsync(tokenEndpoint, user, password, ct);
var headers = new Metadata { { "authorization", $"Bearer {token}" } };

// h2c: plain-text HTTP/2, which the gRPC port of the service speaks.
using var channel = GrpcChannel.ForAddress(address);
var client = new Carts.CartsClient(channel);
var cartKey = $"grpc-demo-{DateTime.UtcNow:HHmmss}";

try
{
    // 3. Client streaming: several items in one call, one answer at the end.
    Console.WriteLine($"== AddItemsClientStream: 3 items to cart {cartKey}");
    using (var call = client.AddItemsClientStream(headers, cancellationToken: ct))
    {
        foreach (var item in new[] { Item(1, "Mug", 9.50m, 2), Item(2, "Tea", 4.25m, 1), Item(1, "Mug", 9.50m, 1) })
        {
            Console.WriteLine($"   -> item {item.Id} x{item.Quantity}");
            await call.RequestStream.WriteAsync(new AddItemRequest { CartKey = cartKey, Item = item }, ct);
        }

        await call.RequestStream.CompleteAsync();
        Print(await call);
    }

    // 4. Bi-directional streaming: an updated cart after every item.
    Console.WriteLine("== AddItemsBidiStream: 2 items, an answer after each");
    using (var call = client.AddItemsBidiStream(headers, cancellationToken: ct))
    {
        var reading = Task.Run(async () =>
        {
            await foreach (var cart in call.ResponseStream.ReadAllAsync(ct))
            {
                Console.Write("   <- ");
                Print(cart);
            }
        }, ct);

        foreach (var item in new[] { Item(3, "Cookies", 2.99m, 3), Item(4, "Spoon", 1.00m, 1) })
        {
            Console.WriteLine($"   -> item {item.Id} x{item.Quantity}");
            await call.RequestStream.WriteAsync(new AddItemRequest { CartKey = cartKey, Item = item }, ct);
        }

        await call.RequestStream.CompleteAsync();
        await reading;
    }

    // 1. Unary.
    Console.WriteLine("== GetCartItems (unary)");
    Print(await client.GetCartItemsAsync(new GetCartRequest { CartKey = cartKey }, headers, cancellationToken: ct));

    // 2. Server streaming: one message per item.
    Console.WriteLine("== StreamCartItems (server streaming)");
    using (var call = client.StreamCartItems(new GetCartRequest { CartKey = cartKey }, headers, cancellationToken: ct))
    {
        await foreach (var item in call.ResponseStream.ReadAllAsync(ct))
        {
            Console.WriteLine($"   <- {Describe(item)}");
        }
    }

    // Errors are status codes.
    Console.WriteLine("== GetCartItems of a cart that does not exist");
    try
    {
        await client.GetCartItemsAsync(new GetCartRequest { CartKey = "no-such-cart" }, headers, cancellationToken: ct);
    }
    catch (RpcException e) when (e.StatusCode == StatusCode.NotFound)
    {
        Console.WriteLine($"   {e.StatusCode}: {e.Status.Detail}");
    }
}
catch (RpcException e) when (e.StatusCode == StatusCode.Cancelled)
{
    Console.WriteLine("Cancelled.");
}

static CartItem Item(int id, string name, decimal price, int quantity)
{
    var units = decimal.Truncate(price);
    return new CartItem
    {
        Id = id,
        Name = name,
        Price = new DecimalValue { Units = (long)units, Nanos = (int)((price - units) * 1_000_000_000m) },
        Quantity = quantity,
    };
}

static string Describe(CartItem item) =>
    $"{item.Id} {item.Name} x{item.Quantity} @ {item.Price.Units + (item.Price.Nanos / 1_000_000_000m):0.00}";

static void Print(CartReply cart) =>
    Console.WriteLine($"cart {cart.CartKey}: {string.Join("; ", cart.Items.Select(Describe))}");

static async Task<string> GetTokenAsync(string endpoint, string user, string password, CancellationToken ct)
{
    using var http = new HttpClient();
    using var form = new FormUrlEncodedContent(new Dictionary<string, string>
    {
        ["grant_type"] = "password",
        ["client_id"] = "shop-client",
        ["username"] = user,
        ["password"] = password,
        ["scope"] = "openid",
    });
    using var response = await http.PostAsync(new Uri(endpoint), form, ct);
    response.EnsureSuccessStatusCode();
    var body = await response.Content.ReadFromJsonAsync<TokenResponse>(ct);
    return body?.AccessToken ?? throw new InvalidOperationException("Keycloak returned no access token.");
}

internal sealed record TokenResponse([property: JsonPropertyName("access_token")] string AccessToken);
