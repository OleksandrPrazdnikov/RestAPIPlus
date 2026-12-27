using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace ApiGateway;

/// <summary>Body of <c>GET /products/{id}/details</c>: the product of the catalog and its properties (for the documentation).</summary>
/// <param name="Product">The product, as <c>GET /catalog/api/v1/products/{id}</c> returns it (with its links).</param>
/// <param name="Properties">Its properties, as <c>GET /catalog/api/v1/products/{id}/properties</c> returns them.</param>
public sealed record ProductDetails(ProductSummary Product, IReadOnlyDictionary<string, string> Properties);

/// <summary>The product part of <see cref="ProductDetails"/>.</summary>
public sealed record ProductSummary(int Id, string Name, string? Description, Uri? Image, int CategoryId, decimal Price, int Amount);

/// <summary>
/// Describes the aggregate <c>GET /products/{id}/details</c> in the gateway's own OpenAPI document ("API Gateway" in the
/// Swagger UI). SwaggerForOcelot could generate it from the downstream documents (GenerateDocsForAggregates), but in
/// version 11 that fails on the OpenAPI 3.1 documents of the services, so the aggregate is described here.
/// </summary>
internal sealed class ProductDetailsDocumentFilter : IDocumentFilter
{
    public void Apply(OpenApiDocument swaggerDoc, DocumentFilterContext context)
    {
        var schema = context.SchemaGenerator.GenerateSchema(typeof(ProductDetails), context.SchemaRepository);
        swaggerDoc.Paths ??= [];
        swaggerDoc.Paths["/products/{id}/details"] = new OpenApiPathItem
        {
            Operations = new Dictionary<HttpMethod, OpenApiOperation>
            {
                [HttpMethod.Get] = new()
                {
                    OperationId = "GetProductDetails",
                    Summary = "The product together with its properties (aggregate of two Catalog Service calls).",
                    Description = "Calls GET /catalog/api/v1/products/{id} and GET /catalog/api/v1/products/{id}/properties with the "
                        + "caller's token and joins the answers. When the catalog refuses one of them, the gateway answers the same.",
                    Parameters =
                    [
                        new OpenApiParameter
                        {
                            Name = "id",
                            In = ParameterLocation.Path,
                            Required = true,
                            Description = "Id of the product.",
                            Schema = new OpenApiSchema { Type = JsonSchemaType.Integer, Format = "int32" },
                        },
                    ],
                    Responses = new OpenApiResponses
                    {
                        ["200"] = new OpenApiResponse
                        {
                            Description = "The product and its properties.",
                            Content = new Dictionary<string, OpenApiMediaType> { ["application/json"] = new() { Schema = schema } },
                        },
                        ["401"] = new OpenApiResponse { Description = "No valid access token." },
                        ["404"] = new OpenApiResponse { Description = "The product does not exist." },
                    },
                    Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("Bearer", swaggerDoc)] = [] }],
                },
            },
        };
    }
}
