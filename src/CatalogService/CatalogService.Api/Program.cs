using ApiCommon;
using CatalogService.Api.Caching;
using CatalogService.Api.GraphQL;
using CatalogService.Application;
using CatalogService.Application.Exceptions;
using CatalogService.Domain.Exceptions;
using CatalogService.Infrastructure;
using OpenTelemetry.Trace;
using Shop.Observability;

var builder = WebApplication.CreateBuilder(args);

// Traces (requests, SQL Server, Service Bus), metrics and logs to Application Insights when a connection string is set.
// See README, "Distributed tracing & logging".
builder.AddObservability("Catalog.API", tracing => tracing.AddSqlClientInstrumentation());

var connectionString = builder.Configuration.GetConnectionString("Catalog")
    ?? throw new InvalidOperationException("Connection string 'Catalog' is not configured.");
builder.Services.AddCatalogApplication().AddCatalogInfrastructure(connectionString);

// Product changes are published to other services (the Cart Service) through a transactional outbox.
// Messaging:Transport = AzureServiceBus sends them to the "catalog-events" topic, see docs/en/08-catalog-cart-integration.md.
builder.Services.AddCatalogIntegrationEvents(builder.Configuration);

// Access tokens of the Keycloak realm restapiplus: the same issuer for every service, "catalog-api" must be in aud.
// See docs/en/10-authorization.md.
// Creating, changing and deleting are for the "admin" role only (policy AdminOnly), see docs/en/13-api-gateway.md.
builder.Services.AddServiceAuthentication(builder.Configuration);

// Lists of categories and products are cached for a minute; any change of the catalog evicts them.
builder.Services.AddOutputCache(options => options.AddPolicy(CatalogListCachePolicy.Name, new CatalogListCachePolicy()));
builder.Services.Configure<Microsoft.AspNetCore.Mvc.MvcOptions>(options => options.Filters.Add<EvictCatalogListsFilter>());

// AddServiceApi has already called AddApiExplorer, the analyzer just cannot see it across the project boundary.
#pragma warning disable AV0031
builder.Services
    .AddServiceApi(exception => exception switch
    {
        ValidationFailedException => new ExceptionMapping(StatusCodes.Status400BadRequest, "Validation failed"),
        NotFoundException => new ExceptionMapping(StatusCodes.Status404NotFound, "Resource not found"),
        ConflictException => new ExceptionMapping(StatusCodes.Status409Conflict, "Conflict with the current state"),
        PreconditionFailedException => new ExceptionMapping(StatusCodes.Status412PreconditionFailed, "Precondition failed"),
        _ => null,
    })
    .AddOpenApi(options => options.ConfigureServiceDocument(
        "Catalog Service API",
        major => major == 1
            ? "Categories and products of the catalog. Version 1: the list of categories is a plain array."
            : "Categories and products of the catalog. Version 2: the list of categories is paginated."));
#pragma warning restore AV0031

// GraphQL API at /graphql over the same services, policies and database. See README, "GraphQL API".
builder.Services.AddCatalogGraphQL(builder.Environment);

var app = builder.Build();

// A fresh SQL Server container has no database yet. Development only: elsewhere migrations are a deployment step.
if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    await app.Services.MigrateCatalogDatabaseAsync();
}

app.UseServiceApi(afterAuthorization: pipeline => pipeline.UseOutputCache());
app.MapCatalogGraphQL();

await app.RunAsync();

/// <summary>Entry point; public for WebApplicationFactory in integration tests.</summary>
public partial class Program;
