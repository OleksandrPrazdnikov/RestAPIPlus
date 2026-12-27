using CatalogService.Application.Exceptions;
using CatalogService.Domain.Exceptions;
using HotChocolate.Execution;

namespace CatalogService.Api.GraphQL;

/// <summary>The codes (<c>extensions.code</c>) of the errors the catalog raises on purpose.</summary>
public static class CatalogErrorCodes
{
    /// <summary>The input breaks a rule of the catalog (REST: 400).</summary>
    public const string ValidationFailed = "VALIDATION_FAILED";

    /// <summary>The category or product does not exist (REST: 404).</summary>
    public const string NotFound = "NOT_FOUND";

    /// <summary>The change contradicts the current state, for example deleting a category with subcategories (REST: 409).</summary>
    public const string Conflict = "CONFLICT";

    /// <summary>expectedVersion is not the stored version: someone changed it in the meantime (REST: 412).</summary>
    public const string PreconditionFailed = "PRECONDITION_FAILED";
}

/// <summary>
/// Gives the errors the catalog raises on purpose a code and their message, the GraphQL counterpart of the
/// problem details of the REST API (400, 404, 409, 412). Anything else stays an unexpected error without details.
/// </summary>
internal sealed class CatalogErrorFilter : IErrorFilter
{
    public IError OnError(IError error)
    {
        ArgumentNullException.ThrowIfNull(error);

        var code = error.Exception switch
        {
            ValidationFailedException => CatalogErrorCodes.ValidationFailed,
            NotFoundException => CatalogErrorCodes.NotFound,
            ConflictException => CatalogErrorCodes.Conflict,
            PreconditionFailedException => CatalogErrorCodes.PreconditionFailed,
            _ => null,
        };

        return code is null
            ? error
            : ErrorBuilder.FromError(error).SetMessage(error.Exception!.Message).SetCode(code).SetException(null).Build();
    }
}
