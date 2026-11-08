namespace CartService.Domain.Exceptions;

/// <summary>A value violates a cart invariant (missing name, negative price, non-positive quantity, ...).</summary>
public sealed class ValidationFailedException : CartException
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
