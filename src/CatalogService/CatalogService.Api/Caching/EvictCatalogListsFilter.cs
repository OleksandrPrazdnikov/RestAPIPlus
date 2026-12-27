using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.OutputCaching;

namespace CatalogService.Api.Caching;

/// <summary>
/// After a request that may have changed the catalog (POST, PUT, PATCH, DELETE) and did not fail, drops every cached list,
/// so a client never waits up to a minute to see its own change.
/// </summary>
internal sealed class EvictCatalogListsFilter(IOutputCacheStore store) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var executed = await next();

        var method = context.HttpContext.Request.Method;
        if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method))
        {
            return;
        }

        if (executed.Exception is null || executed.ExceptionHandled)
        {
            await store.EvictByTagAsync(CatalogListCachePolicy.Tag, context.HttpContext.RequestAborted);
        }
    }
}
