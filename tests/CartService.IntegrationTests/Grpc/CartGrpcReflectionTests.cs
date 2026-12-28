using Grpc.Core;
using Grpc.Reflection.V1Alpha;

namespace CartService.IntegrationTests.Grpc;

/// <summary>In Development the service describes its contract (server reflection) without a token, for grpcurl, grpcui and Postman.</summary>
public sealed class CartGrpcReflectionTests : IDisposable
{
    private readonly CartGrpcFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    [Fact]
    public async Task Reflection_ListsTheCartsService_WithoutAToken()
    {
        var client = new ServerReflection.ServerReflectionClient(_fixture.Channel);
        using var call = client.ServerReflectionInfo();

        await call.RequestStream.WriteAsync(new ServerReflectionRequest { ListServices = string.Empty });
        await call.RequestStream.CompleteAsync();
        Assert.True(await call.ResponseStream.MoveNext());

        Assert.Contains(call.ResponseStream.Current.ListServicesResponse.Service, s => s.Name == "restapiplus.cart.v1.Carts");
    }
}
