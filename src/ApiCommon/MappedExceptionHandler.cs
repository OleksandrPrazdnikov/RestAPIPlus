using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;

namespace ApiCommon;

/// <summary>The HTTP meaning of an exception: the status code and the short title of the problem.</summary>
public readonly record struct ExceptionMapping(int Status, string Title);

/// <summary>
/// Turns the exceptions a service raises on purpose into RFC 9457 problem details. What each exception means
/// is decided by the service, through the mapping it registers; anything unmapped stays an unhandled error (500).
/// </summary>
internal sealed class MappedExceptionHandler(IProblemDetailsService problemDetails, Func<Exception, ExceptionMapping?> map) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (map(exception) is not { } mapping)
        {
            return false;
        }

        httpContext.Response.StatusCode = mapping.Status;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = { Status = mapping.Status, Title = mapping.Title, Detail = exception.Message },
        }).ConfigureAwait(false);
    }
}
