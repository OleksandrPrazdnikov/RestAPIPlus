namespace CatalogService.Domain.Exceptions;

/// <summary>A value violates a catalog invariant (missing name, negative price, unknown reference, ...).</summary>
public sealed class ValidationFailedException : CatalogException
{
    public ValidationFailedException()
    {
    }

    public ValidationFailedException(string message)
        : base(message)
    {
    }

    public ValidationFailedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
