using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;

namespace Shop.BuildingBlocks;

/// <summary>A business rule was violated by the current state of an aggregate (HTTP 409).</summary>
public class DomainException(string message) : Exception(message);

/// <summary>Input does not satisfy business validation rules (HTTP 400).</summary>
public sealed class DomainValidationException(string message) : DomainException(message);

/// <summary>Maps domain exceptions to RFC 7807 problem details instead of leaking 500s.</summary>
internal sealed class DomainExceptionHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        // Minimal APIs throw this in Development for unbindable parameters or malformed JSON;
        // it carries its own status code (400), which the default handler would turn into a 500.
        if (exception is BadHttpRequestException badRequest)
        {
            httpContext.Response.StatusCode = badRequest.StatusCode;
            return await problemDetails.TryWriteAsync(new ProblemDetailsContext
            {
                HttpContext = httpContext,
                Exception = exception,
                ProblemDetails = { Title = "Invalid request", Detail = badRequest.Message },
            }).ConfigureAwait(false);
        }

        if (exception is not DomainException domainException)
        {
            return false;
        }

        httpContext.Response.StatusCode = domainException is DomainValidationException
            ? StatusCodes.Status400BadRequest
            : StatusCodes.Status409Conflict;

        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = { Title = "Business rule violation", Detail = domainException.Message },
        }).ConfigureAwait(false);
    }
}
