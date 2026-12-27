using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Ocelot.Middleware;
using Ocelot.Multiplexer;

namespace ApiGateway;

/// <summary>
/// Joins the answers of the routes <c>product</c> and <c>properties</c> into one object <c>{ "product": ..., "properties": ... }</c>.
/// When the catalog refuses one of them (401 without a token, 404 for an unknown product), the gateway answers the same.
/// </summary>
public sealed class ProductDetailsAggregator : IDefinedAggregator
{
    public async Task<DownstreamResponse> Aggregate(List<HttpContext> responses)
    {
        ArgumentNullException.ThrowIfNull(responses);

        var parts = responses.ToDictionary(
            context => context.Items.DownstreamRoute().Key,
            context => context.Items.DownstreamResponse(),
            StringComparer.Ordinal);

        // The product first: its error says more than the one of the properties.
        foreach (var key in new[] { "product", "properties" })
        {
            var part = parts[key];
            if ((int)part.StatusCode is < 200 or > 299)
            {
                return await PassOnAsync(part);
            }
        }

        var body = new JsonObject
        {
            ["product"] = JsonNode.Parse(await parts["product"].Content.ReadAsStringAsync()),
            ["properties"] = JsonNode.Parse(await parts["properties"].Content.ReadAsStringAsync()),
        };
        return new DownstreamResponse(
            new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
            HttpStatusCode.OK,
            new List<Header>(),
            "OK");
    }

    private static async Task<DownstreamResponse> PassOnAsync(DownstreamResponse failed)
    {
        var content = await failed.Content.ReadAsStringAsync();
        var mediaType = failed.Content.Headers.ContentType?.MediaType ?? "application/problem+json";
        var headers = failed.Headers.Where(h => h.Key.Equals("WWW-Authenticate", StringComparison.OrdinalIgnoreCase)).ToList();
        return new DownstreamResponse(new StringContent(content, Encoding.UTF8, mediaType), failed.StatusCode, headers, failed.ReasonPhrase);
    }
}
