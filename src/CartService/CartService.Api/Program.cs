using ApiCommon;
using CartService.Application;
using CartService.Application.Exceptions;
using CartService.Domain.Exceptions;
using CartService.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Cart")
    ?? throw new InvalidOperationException("Connection string 'Cart' is not configured.");

// Optional: with a catalog address the cart takes name and price of an item from the Catalog Service.
var catalogBaseUrl = builder.Configuration["Catalog:BaseUrl"];
builder.Services.AddCartApplication().AddCartInfrastructure(
    connectionString,
    string.IsNullOrWhiteSpace(catalogBaseUrl) ? null : new Uri(catalogBaseUrl));

// Listener of catalog changes: when a product's name, price or image changes in the Catalog Service, the carts follow.
// Messaging:Transport = AzureServiceBus reads the "catalog-events" topic, see docs/en/08-catalog-cart-integration.md.
builder.Services.AddCartIntegrationEvents(builder.Configuration);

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

var app = builder.Build();
app.UseServiceApi();

await app.RunAsync();

/// <summary>Entry point; public for WebApplicationFactory in integration tests.</summary>
public partial class Program;
