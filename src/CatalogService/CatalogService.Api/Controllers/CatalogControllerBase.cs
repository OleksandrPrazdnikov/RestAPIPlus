using Asp.Versioning;
using CatalogService.Api.Hypermedia;
using Microsoft.AspNetCore.Mvc;

namespace CatalogService.Api.Controllers;

/// <remarks>
/// Every endpoint needs a valid access token (401 without one). Reading is open to any role;
/// creating, changing and deleting are for the Manager role only (403 for the others).
/// </remarks>
[ApiController]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
public abstract class CatalogControllerBase : ControllerBase
{
    /// <summary>Links of the API version the current request was routed to.</summary>
    protected ApiLinks Links => new(HttpContext.ApiVersioningFeature.RequestedApiVersion?.MajorVersion ?? 1);

    /// <summary>Tells the client which version of the resource it is looking at; it sends it back in <c>If-Match</c> to change it safely.</summary>
    protected void SetETag(int version) => Response.Headers.ETag = $"\"{version}\"";

    /// <summary>
    /// The version the client says it read (<c>If-Match</c>), or <see langword="null"/> when it did not send the header
    /// or sent <c>*</c>. A value that is not a version of ours never matches.
    /// </summary>
    protected int? IfMatchVersion()
    {
        var header = Request.Headers.IfMatch.ToString().Trim();
        if (header.Length == 0 || header == "*")
        {
            return null;
        }

        var tag = header.Split(',')[0].Trim();
        if (tag.StartsWith("W/", StringComparison.Ordinal))
        {
            tag = tag[2..];
        }

        return int.TryParse(tag.Trim('"'), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var version)
            ? version
            : -1;
    }
}
