using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace ApiCommon;

/// <summary>
/// ASP.NET lists <c>text/plain</c> and <c>text/json</c> next to <c>application/json</c> for every typed response.
/// The APIs speak JSON only, and errors are problem details, so the documents say exactly that.
/// </summary>
internal sealed class ResponseMediaTypesTransformer : IOpenApiDocumentTransformer
{
    private const string Json = "application/json";
    private const string ProblemJson = "application/problem+json";

    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        var responses = document.Paths.Values
            .Where(path => path.Operations is not null)
            .SelectMany(path => path.Operations!.Values)
            .Where(operation => operation.Responses is not null)
            .SelectMany(operation => operation.Responses!.Values);
        foreach (var response in responses)
        {
            if (response.Content is not { } content)
            {
                continue;
            }

            content.Remove("text/plain");
            content.Remove("text/json");

            if (content.TryGetValue(Json, out var media) && media.Schema is OpenApiSchemaReference { Reference.Id: "ProblemDetails" })
            {
                content.Remove(Json);
                content[ProblemJson] = media;
            }
        }

        return Task.CompletedTask;
    }
}
