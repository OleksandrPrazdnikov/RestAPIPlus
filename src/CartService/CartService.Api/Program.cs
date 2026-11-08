using System.Text.Json.Serialization;
using Asp.Versioning;
using CartService.Api.ErrorHandling;
using CartService.Application;
using CartService.Infrastructure;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Cart")
    ?? throw new InvalidOperationException("Connection string 'Cart' is not configured.");
builder.Services.AddCartApplication().AddCartInfrastructure(connectionString);

builder.Services.AddControllers()
    .AddJsonOptions(options => options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull);

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<CartExceptionHandler>();

// The version is part of the URL (/api/v1/...). Every version gets an OpenAPI document of its own.
builder.Services
    .AddApiVersioning(options =>
    {
        options.DefaultApiVersion = new ApiVersion(1, 0);
        options.AssumeDefaultVersionWhenUnspecified = false;
        options.ReportApiVersions = true;
        options.ApiVersionReader = new UrlSegmentApiVersionReader();
    })
    .AddMvc()
    .AddApiExplorer(options =>
    {
        options.GroupNameFormat = "'v'V";
        options.SubstituteApiVersionInUrl = true;
    })
    .AddOpenApi(options => options.Document.AddDocumentTransformer((document, _, _) =>
    {
        document.Info ??= new();
        document.Info.Title = "Cart Service API";
        document.Info.Description = options.Description.ApiVersion.MajorVersion == 1
            ? "Shopping carts. Version 1: getting a cart returns the cart model, its key and its items."
            : "Shopping carts. Version 2: getting a cart returns the list of its items.";
        return Task.CompletedTask;
    }));

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

app.MapOpenApi().WithDocumentPerVersion();
app.MapScalarApiReference(options => options.AddDocuments("v1", "v2"));
app.MapControllers();

await app.RunAsync();

/// <summary>Entry point; public for WebApplicationFactory in integration tests.</summary>
public partial class Program;
