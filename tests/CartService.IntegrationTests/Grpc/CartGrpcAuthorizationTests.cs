using CartService.Grpc.V1;
using Grpc.Core;
using RestAPIPlus.Tests;
using static CartService.IntegrationTests.Grpc.CartGrpcFixture;

namespace CartService.IntegrationTests.Grpc;

/// <summary>The gRPC API is open to the same roles as the REST API: UNAUTHENTICATED without a valid token, PERMISSION_DENIED without a shop role.</summary>
public sealed class CartGrpcAuthorizationTests : IDisposable
{
    private readonly CartGrpcFixture _fixture = new();

    private Carts.CartsClient Client => _fixture.Client;

    public void Dispose() => _fixture.Dispose();

    [Theory]
    [InlineData(TestJwt.StoreCustomer)]
    [InlineData(TestJwt.Manager)]
    [InlineData(TestJwt.Admin)]
    public async Task EveryCallType_IsOpenToTheShopRoles(string role)
    {
        var key = $"grpc-{role}";
        var headers = As(role);

        await Client.AddItemsClientStream(headers).WriteAllAndCompleteAsync(Add(key, Item(1)));

        using (var bidi = Client.AddItemsBidiStream(headers))
        {
            await bidi.RequestStream.WriteAsync(Add(key, Item(2)));
            Assert.True(await bidi.ResponseStream.MoveNext());
            await bidi.RequestStream.CompleteAsync();
        }

        Assert.Equal(2, (await Client.GetCartItemsAsync(new GetCartRequest { CartKey = key }, headers)).Items.Count);
        using var stream = Client.StreamCartItems(new GetCartRequest { CartKey = key }, headers);
        Assert.Equal(2, await stream.ResponseStream.ReadAllAsync().CountAsync());
        Assert.Single((await Client.RemoveItemAsync(new RemoveItemRequest { CartKey = key, ItemId = 1 }, headers)).Items);
    }

    public static TheoryData<string?> InvalidTokens => new()
    {
        { (string?)null },
        { TestJwt.CreateForgedToken(TestJwt.Manager) },
        { TestJwt.CreateTokenForAudience("catalog-api", TestJwt.Manager) },
    };

    [Theory]
    [MemberData(nameof(InvalidTokens))]
    public async Task WithoutAValidToken_EveryCallType_IsUnauthenticated(string? token)
    {
        var headers = WithToken(token);

        Assert.Equal(StatusCode.Unauthenticated, (await CallAllAsync(headers)).Distinct().Single());
    }

    [Fact]
    public async Task TokenWithoutAShopRole_EveryCallType_IsPermissionDenied()
    {
        var headers = WithToken(TestJwt.CreateToken("nobody"));

        Assert.Equal(StatusCode.PermissionDenied, (await CallAllAsync(headers)).Distinct().Single());
    }

    /// <summary>Makes one call of every kind and returns the status code of each.</summary>
    private async Task<List<StatusCode>> CallAllAsync(Metadata headers)
    {
        var codes = new List<StatusCode>();

        async Task Expect(Func<Task> call) =>
            codes.Add((await Assert.ThrowsAsync<RpcException>(call)).StatusCode);

        await Expect(async () => await Client.GetCartItemsAsync(new GetCartRequest { CartKey = "alice" }, headers));
        await Expect(async () =>
        {
            using var call = Client.StreamCartItems(new GetCartRequest { CartKey = "alice" }, headers);
            await call.ResponseStream.MoveNext();
        });
        await Expect(async () =>
        {
            using var call = Client.AddItemsClientStream(headers);
            await call.ResponseAsync;
        });
        await Expect(async () =>
        {
            using var call = Client.AddItemsBidiStream(headers);
            await call.ResponseStream.MoveNext();
        });
        await Expect(async () => await Client.RemoveItemAsync(new RemoveItemRequest { CartKey = "alice", ItemId = 1 }, headers));
        return codes;
    }
}
