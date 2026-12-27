using System.Net.Http.Json;
using CartService.Grpc.V1;
using Grpc.Core;
using static CartService.IntegrationTests.Grpc.CartGrpcFixture;

namespace CartService.IntegrationTests.Grpc;

/// <summary>The four call types of the gRPC API (and RemoveItem) against the real service and a throw-away MongoDB database.</summary>
public sealed class CartGrpcServiceTests : IDisposable
{
    private readonly CartGrpcFixture _fixture = new();

    private Carts.CartsClient Client => _fixture.Client;

    public void Dispose() => _fixture.Dispose();

    [Fact]
    public async Task GetCartItems_Unary_ReturnsTheCartWithItsItems()
    {
        await Client.AddItemsClientStream(As()).WriteAllAndCompleteAsync(
            Add("unary", Item(1, quantity: 2, price: 9.5m, image: "https://img.test/1.png")), Add("unary", Item(2, price: 0.01m)));

        var cart = await Client.GetCartItemsAsync(new GetCartRequest { CartKey = "unary" }, As());

        Assert.Equal("unary", cart.CartKey);
        Assert.Collection(
            cart.Items,
            item =>
            {
                Assert.Equal(1, item.Id);
                Assert.Equal("Item 1", item.Name);
                Assert.Equal(9.5m, ToDecimal(item.Price));
                Assert.Equal(2, item.Quantity);
                Assert.Equal("https://img.test/1.png", item.Image);
            },
            item =>
            {
                Assert.Equal(2, item.Id);
                Assert.Equal(0.01m, ToDecimal(item.Price));
                Assert.Equal(string.Empty, item.Image);
            });
        Assert.True(await _fixture.Logs.WaitForAsync("gRPC GetCartItems completed for cart unary: 2 item(s)"));
    }

    [Fact]
    public async Task GetCartItems_UnknownCart_IsNotFound()
    {
        var error = await Assert.ThrowsAsync<RpcException>(async () =>
            await Client.GetCartItemsAsync(new GetCartRequest { CartKey = "nobody-has-this-cart" }, As()));

        Assert.Equal(StatusCode.NotFound, error.StatusCode);
        Assert.Contains("nobody-has-this-cart", error.Status.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StreamCartItems_ServerStreaming_SendsEveryItemAsAMessage()
    {
        await Client.AddItemsClientStream(As()).WriteAllAndCompleteAsync(
            Add("server-stream", Item(1)), Add("server-stream", Item(2)), Add("server-stream", Item(3)));

        using var call = Client.StreamCartItems(new GetCartRequest { CartKey = "server-stream" }, As());
        var items = new List<CartItem>();
        await foreach (var item in call.ResponseStream.ReadAllAsync())
        {
            items.Add(item);
        }

        Assert.Equal([1, 2, 3], items.Select(i => i.Id));
        Assert.Equal(StatusCode.OK, call.GetStatus().StatusCode);
        Assert.True(await _fixture.Logs.WaitForAsync("Cart server-stream: streamed item 3 (3 of 3)"));
    }

    [Fact]
    public async Task StreamCartItems_UnknownCart_IsNotFound()
    {
        using var call = Client.StreamCartItems(new GetCartRequest { CartKey = "missing" }, As());

        var error = await Assert.ThrowsAsync<RpcException>(() => call.ResponseStream.MoveNext());

        Assert.Equal(StatusCode.NotFound, error.StatusCode);
    }

    [Fact]
    public async Task AddItemsClientStream_AddsEveryItemAndReturnsTheUpdatedCartOnce()
    {
        using var call = Client.AddItemsClientStream(As());
        await call.RequestStream.WriteAsync(Add("client-stream", Item(1, quantity: 1)));
        await call.RequestStream.WriteAsync(new AddItemRequest { Item = Item(2, quantity: 3) });
        await call.RequestStream.WriteAsync(Add("client-stream", Item(1, quantity: 2, name: "Renamed")));
        await call.RequestStream.CompleteAsync();

        var cart = await call;

        Assert.Equal("client-stream", cart.CartKey);
        Assert.Collection(
            cart.Items,
            item => Assert.Equal((1, "Renamed", 3), (item.Id, item.Name, item.Quantity)),
            item => Assert.Equal((2, 3), (item.Id, item.Quantity)));
        Assert.Equal(3, _fixture.Logs.Messages.Count(m => m.StartsWith("gRPC AddItemsClientStream received message", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task AddItemsClientStream_ItemsForAnotherCart_AreRejected()
    {
        var error = await Assert.ThrowsAsync<RpcException>(() =>
            Client.AddItemsClientStream(As()).WriteAllAndCompleteAsync(Add("first", Item(1)), Add("second", Item(2))));

        Assert.Equal(StatusCode.InvalidArgument, error.StatusCode);
    }

    [Fact]
    public async Task AddItemsClientStream_EmptyStream_IsInvalidArgument()
    {
        var error = await Assert.ThrowsAsync<RpcException>(() => Client.AddItemsClientStream(As()).WriteAllAndCompleteAsync());

        Assert.Equal(StatusCode.InvalidArgument, error.StatusCode);
    }

    [Fact]
    public async Task AddItemsBidiStream_AnswersEveryItemWithTheUpdatedCart()
    {
        using var call = Client.AddItemsBidiStream(As());

        await call.RequestStream.WriteAsync(Add("bidi", Item(1)));
        Assert.True(await call.ResponseStream.MoveNext());
        Assert.Equal([1], call.ResponseStream.Current.Items.Select(i => i.Id));

        await call.RequestStream.WriteAsync(Add("bidi", Item(2, quantity: 4)));
        Assert.True(await call.ResponseStream.MoveNext());
        Assert.Equal([(1, 1), (2, 4)], call.ResponseStream.Current.Items.Select(i => (i.Id, i.Quantity)));

        await call.RequestStream.WriteAsync(Add("bidi-other", Item(7)));
        Assert.True(await call.ResponseStream.MoveNext());
        Assert.Equal("bidi-other", call.ResponseStream.Current.CartKey);

        await call.RequestStream.CompleteAsync();
        Assert.False(await call.ResponseStream.MoveNext());
        Assert.Equal(StatusCode.OK, call.GetStatus().StatusCode);
    }

    [Fact]
    public async Task AddItemsBidiStream_InvalidItem_EndsTheCallWithInvalidArgument()
    {
        using var call = Client.AddItemsBidiStream(As());

        await call.RequestStream.WriteAsync(Add("bidi-invalid", Item(1, quantity: 0)));
        var error = await Assert.ThrowsAsync<RpcException>(() => call.ResponseStream.MoveNext());

        Assert.Equal(StatusCode.InvalidArgument, error.StatusCode);
        Assert.Contains("Quantity", error.Status.Detail, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(1, -500_000_000)]
    [InlineData(0, 1_000_000_000)]
    public async Task MalformedPrice_IsInvalidArgument(long units, int nanos)
    {
        var item = Item(1);
        item.Price = new DecimalValue { Units = units, Nanos = nanos };

        var error = await Assert.ThrowsAsync<RpcException>(() =>
            Client.AddItemsClientStream(As()).WriteAllAndCompleteAsync(Add("bad-price", item)));

        Assert.Equal(StatusCode.InvalidArgument, error.StatusCode);
    }

    [Fact]
    public async Task MissingPriceOrMalformedImage_IsInvalidArgument()
    {
        var noPrice = Item(1);
        noPrice.Price = null;

        var errors = new[]
        {
            await Assert.ThrowsAsync<RpcException>(() => Client.AddItemsClientStream(As()).WriteAllAndCompleteAsync(Add("bad", noPrice))),
            await Assert.ThrowsAsync<RpcException>(() =>
                Client.AddItemsClientStream(As()).WriteAllAndCompleteAsync(Add("bad", Item(1, image: "not a url")))),
            await Assert.ThrowsAsync<RpcException>(() =>
                Client.AddItemsClientStream(As()).WriteAllAndCompleteAsync(Add("bad", Item(1, image: "ftp://img.test/1.png")))),
        };

        Assert.All(errors, error => Assert.Equal(StatusCode.InvalidArgument, error.StatusCode));
    }

    [Fact]
    public async Task RemoveItem_ReturnsTheCartWithoutTheItem_AndNotFoundForAnUnknownItem()
    {
        await Client.AddItemsClientStream(As()).WriteAllAndCompleteAsync(Add("remove", Item(1)), Add("remove", Item(2)));

        var cart = await Client.RemoveItemAsync(new RemoveItemRequest { CartKey = "remove", ItemId = 1 }, As());
        var error = await Assert.ThrowsAsync<RpcException>(async () =>
            await Client.RemoveItemAsync(new RemoveItemRequest { CartKey = "remove", ItemId = 1 }, As()));

        Assert.Equal([2], cart.Items.Select(i => i.Id));
        Assert.Equal(StatusCode.NotFound, error.StatusCode);
    }

    [Fact]
    public async Task RestAndGrpc_SeeTheSameCarts()
    {
        await Client.AddItemsClientStream(As()).WriteAllAndCompleteAsync(Add("shared", Item(5, quantity: 2)));
        using var http = _fixture.CreateHttpClient();

        var items = await http.GetFromJsonAsync<List<RestItem>>(new Uri("/api/v2/carts/shared", UriKind.Relative));

        var item = Assert.Single(items!);
        Assert.Equal((5, 2, 9.5m), (item.Id, item.Quantity, item.Price));
    }

    private sealed record RestItem(int Id, string Name, decimal Price, int Quantity);
}

internal static class ClientStreamExtensions
{
    /// <summary>Sends the messages, completes the request stream and waits for the single answer.</summary>
    public static async Task<CartReply> WriteAllAndCompleteAsync(this AsyncClientStreamingCall<AddItemRequest, CartReply> call, params AddItemRequest[] requests)
    {
        using (call)
        {
            foreach (var request in requests)
            {
                await call.RequestStream.WriteAsync(request);
            }

            await call.RequestStream.CompleteAsync();
            return await call;
        }
    }
}
