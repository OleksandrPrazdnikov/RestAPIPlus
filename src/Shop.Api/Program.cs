using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Shop.BuildingBlocks;
using Shop.BuildingBlocks.Outbox;
using Shop.Catalog;
using Shop.Contracts;
using Shop.Messaging.AzureServiceBus;
using Shop.Ordering;
using Shop.Reporting;
using Shop.Warehouse;

var builder = WebApplication.CreateBuilder(args);

IModule[] modules = [new CatalogModule(), new OrderingModule(), new WarehouseModule(), new ReportingModule()];

builder.Services.AddBuildingBlocks();

// Integration events between modules: in-process by default, Azure Service Bus topic when
// Messaging:Transport = AzureServiceBus (local emulator: docker-compose.yml, see docs/en/06-messaging.md).
builder.Services.AddShopMessaging(builder.Configuration, typeof(OrderPlaced).Assembly);

// Transactional outbox: modules store events in the same transaction as their data; the dispatcher
// publishes them through the transport above, the background relay retries what was not published.
builder.Services.AddOutbox(builder.Configuration, typeof(OrderPlaced).Assembly);
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// One identity provider (Keycloak / Entra ID / Duende) for every client instead of four
// separate authentication implementations. Authority/Audience come from configuration;
// locally tokens can be issued with `dotnet user-jwts create --role customer`.
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
var authorization = builder.Services.AddAuthorizationBuilder();
foreach (var role in Roles.All)
{
    authorization.AddPolicy(role, policy => policy.RequireRole(role));
}

// Public endpoints (Web UI and mobile API) are throttled per user, or per IP for anonymous calls.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.User.Identity?.Name ?? context.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 100, Window = TimeSpan.FromSeconds(10) }));
});

builder.Services.AddHealthChecks();
builder.Services.AddOpenApi();

foreach (var module in modules)
{
    module.Register(builder.Services);
}

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapHealthChecks("/health").AllowAnonymous();

foreach (var module in modules)
{
    module.MapEndpoints(app);
}

await app.RunAsync().ConfigureAwait(false);

/// <summary>Entry point; public for WebApplicationFactory in integration tests.</summary>
public partial class Program;
