using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;

namespace ApiGateway.Tests;

/// <summary>The gateway with its real ocelot.json in front of fake services: routing, the Authorization header, the aggregate and Swagger.</summary>
public sealed class ApiGatewayTests : IClassFixture<FakeServices>, IDisposable
{
    private readonly FakeServices _services;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;

    public ApiGatewayTests(FakeServices services)
    {
        _services = services;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
            .UseSetting("DownstreamHosts:0:From", "localhost:5090")
            .UseSetting("DownstreamHosts:0:To", services.CatalogAddress.Authority)
            .UseSetting("DownstreamHosts:1:From", "localhost:5100")
            .UseSetting("DownstreamHosts:1:To", services.CartAddress.Authority));
        _client = _factory.CreateClient();
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test-token");
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private static Uri Url(string path) => new(path, UriKind.Relative);

    [Fact]
    public async Task CatalogRoute_ReachesTheCatalog_WithQueryAndToken()
    {
        var page = (await _client.GetFromJsonAsync<JsonObject>(Url("/catalog/api/v1/products?page=3")))!;

        Assert.Equal(3, (int)page["page"]!);
        Assert.Equal("Bearer test-token", _services.LastCatalogAuthorization);
    }

    [Fact]
    public async Task CatalogRoute_PassesOnChanges()
    {
        var response = await _client.PostAsJsonAsync(Url("/catalog/api/v1/categories"), new { name = "Phones" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task CatalogGraphQLRoute_PassesTheQueryAndTokenToTheCatalog()
    {
        var response = await _client.PostAsJsonAsync(Url("/catalog/graphql"), new { query = "{ categories { items { name } } }" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Contains("categories", (string)body["data"]!["echo"]!, StringComparison.Ordinal);
        Assert.Equal("Bearer test-token", _services.LastCatalogAuthorization);
    }

    [Fact]
    public async Task CartRoute_ReachesTheCart()
    {
        var cart = (await _client.GetFromJsonAsync<JsonObject>(Url("/cart/api/v1/carts/abc")))!;

        Assert.Equal("abc", (string)cart["key"]!);
    }

    [Fact]
    public async Task TraceOfTheClient_IsContinuedDownstream_WithTheGatewayAsParent()
    {
        const string traceId = "4bf92f3577b34da6a3ce929d0e0e4736";
        const string clientSpanId = "00f067aa0ba902b7";
        using var request = new HttpRequestMessage(HttpMethod.Get, Url("/catalog/api/v1/products"));
        request.Headers.Add("traceparent", $"00-{traceId}-{clientSpanId}-01");

        using var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        // The response names the trace, so a client can look the request up in Application Insights.
        Assert.Equal(traceId, Assert.Single(response.Headers.GetValues("X-Trace-Id")));
        Assert.StartsWith($"00-{traceId}-", Assert.Single(response.Headers.GetValues("traceresponse")), StringComparison.Ordinal);

        // The catalog gets the same trace, but with the gateway's outgoing call as its parent instead of the client's span.
        var downstream = _services.LastCatalogTraceParent!.Split('-');
        Assert.Equal(traceId, downstream[1]);
        Assert.NotEqual(clientSpanId, downstream[2]);
    }

    [Fact]
    public async Task EveryResponse_CarriesATraceId_EvenWithoutTraceFromTheClient()
    {
        using var response = await _client.GetAsync(Url("/products/1/details"));

        var traceId = Assert.Single(response.Headers.GetValues("X-Trace-Id"));
        Assert.Matches("^[0-9a-f]{32}$", traceId);
    }

    [Fact]
    public async Task WithoutToken_TheServiceDecides_401()
    {
        using var anonymous = _factory.CreateClient();

        var response = await anonymous.GetAsync(Url("/catalog/api/v1/products"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ProductDetails_JoinsTheProductAndItsProperties()
    {
        var response = await _client.GetAsync(Url("/products/1/details"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var details = (await response.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal("Phone", (string)details["product"]!["name"]!);
        Assert.Equal("Samsung", (string)details["properties"]!["brand"]!);
        Assert.Equal("S10", (string)details["properties"]!["model"]!);
    }

    [Fact]
    public async Task ProductDetails_OfAnUnknownProduct_Return404()
    {
        var response = await _client.GetAsync(Url("/products/2/details"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ProductDetails_WithoutToken_Return401()
    {
        using var anonymous = _factory.CreateClient();

        var response = await anonymous.GetAsync(Url("/products/1/details"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("Bearer", response.Headers.WwwAuthenticate.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/swagger/docs/v1/catalog", "/catalog/api/v1/products")]
    [InlineData("/swagger/docs/v2/catalog", "/catalog/api/v2/products")]
    [InlineData("/swagger/docs/v1/cart", "/cart/api/v1/carts")]
    public async Task Swagger_ServesTheServiceDocuments_WithThePathsOfTheGateway(string document, string path)
    {
        var json = (await _client.GetFromJsonAsync<JsonObject>(Url(document)))!;

        Assert.True(json["paths"]!.AsObject().ContainsKey(path), json["paths"]!.ToJsonString());
    }

    [Fact]
    public async Task Swagger_DocumentsTheAggregate()
    {
        var json = (await _client.GetFromJsonAsync<JsonObject>(Url("/swagger/docs/gateway/gateway")))!;

        Assert.True(json["paths"]!.AsObject().ContainsKey("/products/{id}/details"), json["paths"]!.ToJsonString());
    }

    [Fact]
    public async Task SwaggerUi_IsServed()
    {
        var response = await _client.GetAsync(Url("/swagger/index.html"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
