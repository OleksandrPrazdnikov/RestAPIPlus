using CartService.Grpc.V1;
using Grpc.Core;
using static CartService.IntegrationTests.Grpc.CartGrpcFixture;

namespace CartService.IntegrationTests.Grpc;

/// <summary>A client that cancels a streaming call stops the server's work; the server logs it as a cancellation, not as an error.</summary>
public sealed class CartGrpcCancellationTests : IDisposable
{
    private readonly CartGrpcFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    [Fact]
    public async Task BidiStream_CancelledByTheClient_StopsTheServerAndIsLoggedAsCancelled()
    {
        using var cancellation = new CancellationTokenSource();
        using var call = _fixture.Client.AddItemsBidiStream(As(), cancellationToken: cancellation.Token);
        await call.RequestStream.WriteAsync(Add("cancel-bidi", Item(1)));
        Assert.True(await call.ResponseStream.MoveNext());

        await cancellation.CancelAsync();

        var error = await Assert.ThrowsAsync<RpcException>(() => call.ResponseStream.MoveNext());
        Assert.Equal(StatusCode.Cancelled, error.StatusCode);
        Assert.True(await _fixture.Logs.WaitForAsync("gRPC /restapiplus.cart.v1.Carts/AddItemsBidiStream from"));
        Assert.DoesNotContain(_fixture.Logs.Messages, m => m.StartsWith("gRPC AddItemsBidiStream completed", StringComparison.Ordinal));

        // The item sent before the cancellation was added; the cart is still usable.
        var cart = await _fixture.Client.GetCartItemsAsync(new GetCartRequest { CartKey = "cancel-bidi" }, As());
        Assert.Equal([1], cart.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task ClientStream_CancelledBeforeCompleting_ReturnsNoCartAndIsLoggedAsCancelled()
    {
        using var cancellation = new CancellationTokenSource();
        using var call = _fixture.Client.AddItemsClientStream(As(), cancellationToken: cancellation.Token);
        await call.RequestStream.WriteAsync(Add("cancel-client", Item(1)));
        Assert.True(await _fixture.Logs.WaitForAsync("Cart cancel-client: item 1 added"));

        await cancellation.CancelAsync();

        var error = await Assert.ThrowsAsync<RpcException>(async () => await call);
        Assert.Equal(StatusCode.Cancelled, error.StatusCode);
        Assert.True(await _fixture.Logs.WaitForAsync("gRPC /restapiplus.cart.v1.Carts/AddItemsClientStream from"));
        Assert.DoesNotContain(_fixture.Logs.Messages, m => m.StartsWith("gRPC AddItemsClientStream completed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ServerStream_WithAnExpiredDeadline_IsDeadlineExceeded()
    {
        using var call = _fixture.Client.StreamCartItems(
            new GetCartRequest { CartKey = "any" }, As(), deadline: DateTime.UtcNow.AddMilliseconds(-1));

        var error = await Assert.ThrowsAsync<RpcException>(() => call.ResponseStream.MoveNext());

        Assert.Equal(StatusCode.DeadlineExceeded, error.StatusCode);
    }
}
