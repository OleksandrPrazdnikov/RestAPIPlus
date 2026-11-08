using Asp.Versioning;
using CatalogService.Api.Hypermedia;
using Microsoft.AspNetCore.Mvc;

namespace CatalogService.Api.Controllers;

[ApiController]
public abstract class CatalogControllerBase : ControllerBase
{
    /// <summary>Links of the API version the current request was routed to.</summary>
    protected ApiLinks Links => new(HttpContext.ApiVersioningFeature.RequestedApiVersion?.MajorVersion ?? 1);
}
