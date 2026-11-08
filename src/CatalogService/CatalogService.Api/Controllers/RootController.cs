using Asp.Versioning;
using CatalogService.Api.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace CatalogService.Api.Controllers;

[ApiVersion("1.0")]
[ApiVersion("2.0")]
[Route("api/v{version:apiVersion}")]
public sealed class RootController : CatalogControllerBase
{
    /// <summary>Entry point of the API; lists where to go next (Richardson level 3).</summary>
    [HttpGet]
    [ProducesResponseType<RootResponse>(StatusCodes.Status200OK)]
    public ActionResult<RootResponse> Get() =>
        new RootResponse("Catalog Service", HttpContext.ApiVersioningFeature.RequestedApiVersion!.ToString(), Links.ForRoot());
}
