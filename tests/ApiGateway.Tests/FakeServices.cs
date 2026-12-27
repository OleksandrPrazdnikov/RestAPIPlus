using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ApiGateway.Tests;

/// <summary>
/// Stand-ins for the Catalog and Cart services on free local ports: just enough endpoints to see what the gateway sends
/// them and does with their answers. Product 1 exists, any other id is 404; without an Authorization header every
/// endpoint answers 401, like the real services.
/// </summary>
public sealed class FakeServices : IAsyncLifetime
{
    private WebApplication? _catalog;
    private WebApplication? _cart;

    public Uri CatalogAddress { get; private set; } = null!;

    public Uri CartAddress { get; private set; } = null!;

    /// <summary>The Authorization header of the last request the fake catalog got.</summary>
    public string? LastCatalogAuthorization { get; private set; }

    /// <summary>The traceparent header of the last request the fake catalog got.</summary>
    public string? LastCatalogTraceParent { get; private set; }

    public async Task InitializeAsync()
    {
        (_catalog, CatalogAddress) = await StartAsync(MapCatalog);
        (_cart, CartAddress) = await StartAsync(MapCart);
    }

    public async Task DisposeAsync()
    {
        if (_catalog is not null)
        {
            await _catalog.DisposeAsync();
        }

        if (_cart is not null)
        {
            await _cart.DisposeAsync();
        }
    }

    private static async Task<(WebApplication App, Uri Address)> StartAsync(Action<WebApplication> map)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        var app = builder.Build();
        app.Use(async (context, next) =>
        {
            if (!context.Request.Path.StartsWithSegments("/openapi", StringComparison.Ordinal)
                && context.Request.Headers.Authorization.Count == 0)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.Headers.WWWAuthenticate = "Bearer";
                return;
            }

            await next(context);
        });
        map(app);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return (app, new Uri(address));
    }

    private void MapCatalog(WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            LastCatalogAuthorization = context.Request.Headers.Authorization.ToString();
            LastCatalogTraceParent = context.Request.Headers["traceparent"].ToString();
            await next(context);
        });
        app.MapGet("/api/v1/products", (int? page) => Results.Json(new { items = new[] { new { id = 1, name = "Phone" } }, page = page ?? 1 }));
        app.MapGet("/api/v1/products/{id:int}", (int id) => id == 1
            ? Results.Json(new { id, name = "Phone", price = 499.99m })
            : Results.Problem(statusCode: 404, title: "Resource not found"));
        app.MapGet("/api/v1/products/{id:int}/properties", (int id) => id == 1
            ? Results.Json(new Dictionary<string, string> { ["brand"] = "Samsung", ["model"] = "S10" })
            : Results.Problem(statusCode: 404, title: "Resource not found"));
        app.MapPost("/api/v1/categories", () => Results.Json(new { id = 7 }, statusCode: 201));
        app.MapPost("/graphql", async (HttpRequest request) =>
            Results.Json(new { data = new { echo = await new StreamReader(request.Body).ReadToEndAsync() } }));
        app.MapGet("/openapi/{version}.json", (string version) => Results.Text(OpenApiDocument("Catalog Service API", version, "products"), "application/json"));
    }

    private static void MapCart(WebApplication app)
    {
        app.MapGet("/api/v1/carts/{key}", (string key) => Results.Json(new { key, items = Array.Empty<object>() }));
        app.MapGet("/openapi/{version}.json", (string version) => Results.Text(OpenApiDocument("Cart Service API", version, "carts"), "application/json"));
    }

    private static string OpenApiDocument(string title, string version, string resource) =>
        new JsonObject
        {
            ["openapi"] = "3.0.1",
            ["info"] = new JsonObject { ["title"] = title, ["version"] = version },
            ["components"] = new JsonObject { ["schemas"] = new JsonObject() },
            ["paths"] = new JsonObject
            {
                [$"/api/{version}/{resource}"] = new JsonObject
                {
                    ["get"] = new JsonObject
                    {
                        ["responses"] = new JsonObject { ["200"] = new JsonObject { ["description"] = "OK" } },
                    },
                },
            },
        }.ToJsonString();
}
