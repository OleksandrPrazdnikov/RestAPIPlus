using ApiCommon;
using CartService.Api.Grpc;
using CartService.Api.Middleware;
using CartService.Application;
using CartService.Application.Exceptions;
using CartService.Domain.Exceptions;
using CartService.Infrastructure;
using Shop.Observability;

var builder = WebApplication.CreateBuilder(args);

// Traces (requests, calls to the Catalog Service, MongoDB, Service Bus), metrics and logs to Application Insights when a
// connection string is set. MongoDB.Driver reports its commands itself. See README, "Distributed tracing & logging".
builder.AddObservability("Cart.API", tracing => tracing.AddSource("MongoDB.Driver"));

var connectionString = builder.Configuration.GetConnectionString("Cart")
    ?? throw new InvalidOperationException("Connection string 'Cart' is not configured.");

// Optional: with a catalog address the cart takes name and price of an item from the Catalog Service.
// The Catalog Service needs an access token too: the cart passes on the token of the user who called it.
var catalogBaseUrl = builder.Configuration["Catalog:BaseUrl"];
builder.Services.AddHttpContextAccessor();
builder.Services.AddTransient<ForwardAccessTokenHandler>();
builder.Services.AddCartApplication().AddCartInfrastructure(
    connectionString,
    string.IsNullOrWhiteSpace(catalogBaseUrl) ? null : new Uri(catalogBaseUrl),
    catalogClient => catalogClient.AddHttpMessageHandler<ForwardAccessTokenHandler>());

// Listener of catalog changes: when a product's name, price or image changes in the Catalog Service, the carts follow.
// Messaging:Transport = AzureServiceBus reads the "catalog-events" topic, see docs/en/08-catalog-cart-integration.md.
builder.Services.AddCartIntegrationEvents(builder.Configuration);

// Access tokens of the Keycloak realm restapiplus: the same issuer for every service, "cart-api" must be in aud.
// See docs/en/10-authorization.md.
builder.Services.AddServiceAuthentication(builder.Configuration);

// AddServiceApi has already called AddApiExplorer, the analyzer just cannot see it across the project boundary.
#pragma warning disable AV0031
builder.Services
    .AddServiceApi(exception => exception switch
    {
        ValidationFailedException => new ExceptionMapping(StatusCodes.Status400BadRequest, "Validation failed"),
        NotFoundException => new ExceptionMapping(StatusCodes.Status404NotFound, "Resource not found"),
        CatalogUnavailableException => new ExceptionMapping(StatusCodes.Status503ServiceUnavailable, "Catalog unavailable"),
        _ => null,
    })
    .AddOpenApi(options => options.ConfigureServiceDocument(
        "Cart Service API",
        major => major == 1
            ? "Shopping carts. Version 1: getting a cart returns the cart model, its key and its items."
            : "Shopping carts. Version 2: getting a cart returns the list of its items."));
#pragma warning restore AV0031

// gRPC API next to REST, over the same ICartService and the same policies (see README, "gRPC API"). It needs HTTP/2:
// without TLS Kestrel cannot offer HTTP/1.1 and HTTP/2 on one port, so gRPC listens on a port of its own (Kestrel:Endpoints).
builder.Services.AddGrpc(options =>
{
    options.Interceptors.Add<GrpcExceptionInterceptor>();
    options.EnableDetailedErrors = builder.Environment.IsDevelopment();
});
// Server reflection lets grpcurl, grpcui and Postman discover the contract without the .proto file.
builder.Services.AddGrpcReflection();

var app = builder.Build();

// Logs who called and what the access token says (claims only, never the token itself), see AccessTokenLoggingMiddleware.
app.UseServiceApi(afterAuthentication: api => api.UseMiddleware<AccessTokenLoggingMiddleware>());
app.MapGrpcService<CartGrpcService>();
// Describes the contract only, no data, so it is open in Development, where the tools need it; elsewhere it is not mapped.
if (app.Environment.IsDevelopment())
{
    app.MapGrpcReflectionService().AllowAnonymous();
}

await app.RunAsync();

/// <summary>Entry point; public for WebApplicationFactory in integration tests.</summary>
public partial class Program;
