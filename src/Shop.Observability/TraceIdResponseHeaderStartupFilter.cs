using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace Shop.Observability;

/// <summary>
/// First middleware of the pipeline: every response, errors included, carries the id of its trace
/// (<see cref="ObservabilityExtensions.TraceIdResponseHeader"/> and <see cref="ObservabilityExtensions.TraceResponseHeader"/>),
/// so a client or the support team can find the request in Application Insights.
/// The headers are set when the response starts, which also replaces those a gateway copied from a downstream answer.
/// </summary>
internal sealed class TraceIdResponseHeaderStartupFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(static (context, nextMiddleware) =>
        {
            context.Response.OnStarting(static state => WriteHeaders((HttpContext)state), context);
            return nextMiddleware(context);
        });
        next(app);
    };

    private static Task WriteHeaders(HttpContext context)
    {
        var activity = context.Features.Get<IHttpActivityFeature>()?.Activity ?? Activity.Current;
        if (activity is { IdFormat: ActivityIdFormat.W3C })
        {
            var headers = context.Response.Headers;
            headers[ObservabilityExtensions.TraceIdResponseHeader] = activity.TraceId.ToHexString();
            headers[ObservabilityExtensions.TraceResponseHeader] =
                $"00-{activity.TraceId.ToHexString()}-{activity.SpanId.ToHexString()}-{(activity.Recorded ? "01" : "00")}";
        }

        return Task.CompletedTask;
    }
}
