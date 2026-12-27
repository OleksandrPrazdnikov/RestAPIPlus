using Microsoft.AspNetCore.OutputCaching;

namespace CatalogService.Api.Caching;

/// <summary>
/// Output cache of the endpoints that return lists (categories, products): one minute, a separate entry per path
/// (so per API version) and per query string (page, page size, category).
/// </summary>
/// <remarks>
/// The built-in default policy never caches a request with an <c>Authorization</c> header, and every request of the catalog
/// has one. The lists are the same for every caller, so this policy caches them anyway. The output cache middleware runs
/// after authorization, so a caller without a valid token still gets 401 and never sees a cached list.
/// Every change of the catalog evicts the lists at once (<see cref="EvictCatalogListsFilter"/>).
/// </remarks>
internal sealed class CatalogListCachePolicy : IOutputCachePolicy
{
    public const string Name = "CatalogList";

    /// <summary>Tag of every cached list; evicting it drops them all.</summary>
    public const string Tag = "catalog-lists";

    public static readonly TimeSpan Duration = TimeSpan.FromMinutes(1);

    ValueTask IOutputCachePolicy.CacheRequestAsync(OutputCacheContext context, CancellationToken cancellation)
    {
        var method = context.HttpContext.Request.Method;
        var cacheable = HttpMethods.IsGet(method) || HttpMethods.IsHead(method);

        context.EnableOutputCaching = true;
        context.AllowCacheLookup = cacheable;
        context.AllowCacheStorage = cacheable;
        context.AllowLocking = true;
        context.CacheVaryByRules.QueryKeys = "*";
        context.ResponseExpirationTimeSpan = Duration;
        context.Tags.Add(Tag);
        return ValueTask.CompletedTask;
    }

    ValueTask IOutputCachePolicy.ServeFromCacheAsync(OutputCacheContext context, CancellationToken cancellation) =>
        ValueTask.CompletedTask;

    ValueTask IOutputCachePolicy.ServeResponseAsync(OutputCacheContext context, CancellationToken cancellation)
    {
        // Only successful lists are kept: a 400 for a wrong page size or a 5xx must not stick for a minute.
        var response = context.HttpContext.Response;
        if (response.StatusCode != StatusCodes.Status200OK || response.Headers.SetCookie.Count > 0)
        {
            context.AllowCacheStorage = false;
        }

        return ValueTask.CompletedTask;
    }
}
