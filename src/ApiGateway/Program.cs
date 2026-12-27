using ApiGateway;
using Microsoft.OpenApi;
using Ocelot.DependencyInjection;
using Ocelot.Middleware;
using Shop.Observability;

// One entry point for the clients of the Catalog and Cart services (Ocelot). See docs/en/13-api-gateway.md.
//   /catalog/api/...           -> Catalog Service /api/...
//   /catalog/graphql           -> Catalog Service /graphql (GraphQL API)
//   /cart/api/...              -> Cart Service /api/...
//   /products/{id}/details     -> product + its properties from the Catalog Service in one answer
//   /swagger                   -> the OpenAPI documents of both services, with the paths of the gateway
// The gateway passes the Authorization header on; the services check the token themselves.
var builder = WebApplication.CreateBuilder(args);

// Traces, metrics and logs to Application Insights when a connection string is set (see README, "Distributed tracing & logging").
// The incoming traceparent is continued and passed on to the services; every response carries X-Trace-Id.
builder.AddObservability("ApiGateway");

builder.Configuration.AddJsonFile("ocelot.json", optional: false, reloadOnChange: false);
// In a container the services are not on localhost: DownstreamHosts moves the routes and the Swagger documents.
builder.Configuration.ApplyDownstreamHostRewrites();

builder.Services.AddOcelot(builder.Configuration)
    .AddSingletonDefinedAggregator<ProductDetailsAggregator>();
// The services' own documents, rewritten to the gateway paths, plus a document of the gateway itself with the aggregate.
builder.Services.AddSwaggerForOcelot(builder.Configuration, options => options.GenerateDocsDocsForGatewayItSelf(gateway =>
{
    gateway.DocumentFilter<ProductDetailsDocumentFilter>();
    gateway.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Description = "Access token of the Keycloak realm restapiplus (client shop-client).",
    });
}));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddHealthChecks();

var app = builder.Build();

// Ocelot answers every request that reaches it, so everything else comes first.
app.UseHealthChecks("/health");
app.UseSwaggerForOcelotUI(options => options.PathToSwaggerGenerator = "/swagger/docs");
await app.UseOcelot();

await app.RunAsync();

/// <summary>Entry point; public for WebApplicationFactory in tests.</summary>
public partial class Program;
